using System.Runtime.InteropServices;
using System.Text;
using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.DataMigrations;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using OperatingSystem = System.OperatingSystem;

namespace Coral.Services.Tests;

/// <summary>
/// A scan keeps every track of a library whose path is spelled another way (task 444: "C:\Users\RUNNER~1\...\music"
/// lost all 14 tracks on the next scan), and of a drive or folder that is gone or can't be read.
/// </summary>
public class LibraryPathTests(DatabaseFixture fixture) : TransactionTestBase(fixture), IDisposable
{
    // Normal: the temp folder is an 8.3 short path on GitHub's Windows runner (C:\Users\RUNNER~1\...)
    private readonly string _root = LibraryPaths.Normalize(Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"coral-library-path-{Guid.NewGuid():N}")).FullName);

    private readonly IEmbeddingService _embeddings = Substitute.For<IEmbeddingService>();
    private readonly LogLines _indexerLog = new();

    public void Dispose()
    {
        foreach (var dir in Directory.EnumerateDirectories(_root, "*", SearchOption.AllDirectories))
            try { File.SetUnixFileMode(dir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
            catch { /* Windows, or a broken link */ }
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    /// <summary>Warnings and errors, as lines.</summary>
    private class LogLines : ILogger<IndexerService>, ILogger<DirectoryScanner>
    {
        public List<string> Warnings { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel >= LogLevel.Warning)
                Warnings.Add(formatter(state, exception));
        }
    }

    private IndexerService Indexer() => new(
        TestDatabase.Context,
        new SearchService(TestDatabase.Context, Substitute.For<IFavoritedMappingHelper>()),
        _indexerLog,
        new ArtworkService(TestDatabase.Context, Substitute.For<ILogger<ArtworkService>>()),
        _embeddings);

    private LibraryService Libraries() => new(
        TestDatabase.Context,
        new ScanChannel(),
        Substitute.For<ILogger<LibraryService>>(),
        Substitute.For<IEmbeddingService>(),
        Substitute.For<IAlbumMappingHelper>(),
        Substitute.For<IFavoritedMappingHelper>());

    /// <summary>A music folder with two albums (Discovery and Who Discovered Me), one subfolder each.</summary>
    private string MusicFolder(string name = "music")
    {
        var folder = Path.Combine(_root, name);
        Copy(TestDataRepository.NeptuneDiscovery.LibraryPath, Path.Combine(folder, "Discovery"));
        Copy(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, Path.Combine(folder, "Who Discovered Me"));
        return folder;
    }

    private static void Copy(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
    }

    private async Task<MusicLibrary> StoredLibrary(string path)
    {
        var library = new MusicLibrary
        {
            Id = Guid.NewGuid(), LibraryPath = path, AudioFiles = [], LastScan = DateTime.MinValue,
        };
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        return library;
    }

    private async Task Scan(MusicLibrary library, bool incremental = false)
    {
        var context = TestDatabase.Context;
        context.ChangeTracker.Clear();
        library = await context.MusicLibraries.AsNoTracking().FirstAsync(l => l.Id == library.Id);
        var scanner = new DirectoryScanner(context, _indexerLog);
        var indexer = Indexer();
        await foreach (var _ in indexer.IndexDirectoryGroups(scanner.ScanLibrary(library, incremental), library, CancellationToken.None))
        {
        }
        await indexer.FinalizeIndexing(library, CancellationToken.None);
        context.ChangeTracker.Clear();
    }

    /// <summary>Each track's id, with what hangs on it: a like (Liked Songs) and a playlist place.</summary>
    private record Kept(List<Guid> TrackIds, List<Guid> Liked, List<Guid> InPlaylist);

    private async Task<Kept> LikeAndListEveryTrack()
    {
        var context = TestDatabase.Context;
        var ids = await Ours(context.Tracks).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync();
        context.Playlists.Add(new Playlist
        {
            Name = "Liked Songs", Description = "", Type = PlaylistType.LikedSongs,
            Tracks = ids.Select((id, i) => new PlaylistTrack { TrackId = id, Position = i }).ToList(),
        });
        context.Playlists.Add(new Playlist
        {
            Name = "Mix", Description = "",
            Tracks = ids.Select((id, i) => new PlaylistTrack { TrackId = id, Position = i }).ToList(),
        });
        await context.SaveChangesAsync();
        context.ChangeTracker.Clear();
        return await Current();
    }

    /// <summary>This test's tracks (the test database has its own).</summary>
    private IQueryable<Track> Ours(IQueryable<Track> tracks) => tracks.Where(t => t.AudioFile.FilePath.StartsWith(_root));

    private async Task<Kept> Current()
    {
        var context = TestDatabase.Context;
        context.ChangeTracker.Clear();
        return new Kept(
            await Ours(context.Tracks).OrderBy(t => t.Id).Select(t => t.Id).ToListAsync(),
            await context.PlaylistTracks.Where(p => p.Playlist.Type == PlaylistType.LikedSongs)
                .OrderBy(p => p.TrackId).Select(p => p.TrackId).ToListAsync(),
            await context.PlaylistTracks.Where(p => p.Playlist.Type == PlaylistType.Normal)
                .OrderBy(p => p.TrackId).Select(p => p.TrackId).ToListAsync());
    }

    private void AssertSame(Kept before, Kept after)
    {
        Assert.NotEmpty(before.TrackIds);
        Assert.Equal(before.TrackIds, after.TrackIds);
        Assert.Equal(before.Liked, after.Liked);
        Assert.Equal(before.InPlaylist, after.InPlaylist);
        _embeddings.DidNotReceiveWithAnyArgs().DeleteEmbeddingsAsync(default!);
    }

    private static readonly bool CaseInsensitiveOs = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS();

    /// <summary>The spellings of a folder; null where the OS has no such spelling.</summary>
    public static TheoryData<string> Spellings() =>
    [
        "doubled separator", "dot dot", "relative", "trailing separator", "forward slashes", "mixed slashes",
        "short name", "other case",
    ];

    private static string? Spell(string folder, string spelling)
    {
        var sep = Path.DirectorySeparatorChar;
        var parent = Path.GetDirectoryName(folder)!;
        var name = Path.GetFileName(folder);
        return spelling switch
        {
            "doubled separator" => parent + sep + sep + name,
            "dot dot" => Path.Combine(folder, "Discovery", "..", "..", name),
            "relative" => Path.GetRelativePath(Environment.CurrentDirectory, folder),
            "trailing separator" => folder + sep,
            "forward slashes" => OperatingSystem.IsWindows() ? folder.Replace('\\', '/') : null,
            "mixed slashes" => OperatingSystem.IsWindows() ? parent.Replace('\\', '/') + '\\' + name : null,
            "short name" => OperatingSystem.IsWindows() ? ShortName(folder) : null,
            "other case" => CaseInsensitiveOs ? folder.ToUpperInvariant() : null,
            _ => throw new ArgumentException(spelling),
        };
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern uint GetShortPathNameW(string longPath, StringBuilder shortPath, uint bufferLength);

    /// <summary>The 8.3 short spelling, or null when the drive makes none.</summary>
    private static string? ShortName(string folder)
    {
        var buffer = new StringBuilder(1024);
        var length = GetShortPathNameW(folder, buffer, (uint)buffer.Capacity);
        var spelled = length == 0 ? null : buffer.ToString();
        return spelled == null || spelled == folder ? null : spelled;
    }

    /// <summary>A folder name with a space and over 8 letters, so Windows gives it a short name.</summary>
    private const string LongFolderName = "My Music Folder";

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task ALibraryRowSpelledAnotherWay_KeepsEveryTrack_OverTwoScans(string spelling)
    {
        var folder = MusicFolder(LongFolderName);
        var spelled = Spell(folder, spelling);
        if (spelled == null)
            return;   // this OS has no such spelling
        var library = await StoredLibrary(spelled);

        await Scan(library);
        var before = await LikeAndListEveryTrack();
        Assert.Equal(3, before.TrackIds.Count);
        await Scan(library);
        await Scan(library);

        AssertSame(before, await Current());
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task AddingAFolder_StoresItsNormalPath_AndKeepsEveryTrack_OverTwoScans(string spelling)
    {
        var folder = MusicFolder(LongFolderName);
        var spelled = Spell(folder, spelling);
        if (spelled == null)
            return;

        var library = Assert.Single((await Libraries().AddMusicFolders([new NewMusicFolder(spelled)])).Libraries);

        var stored = await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.LibraryPath != "");
        Assert.Equal(LibraryPaths.Normalize(folder), stored.LibraryPath, LibraryPaths.Comparer);
        Assert.False(stored.LibraryPath.EndsWith(Path.DirectorySeparatorChar));
        await Scan(library);
        var before = await LikeAndListEveryTrack();
        await Scan(library);
        await Scan(library);
        AssertSame(before, await Current());
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task TheSameFolderInTwoSpellings_IsAddedOnce(string spelling)
    {
        var folder = MusicFolder(LongFolderName);
        var spelled = Spell(folder, spelling);
        if (spelled == null)
            return;

        Assert.Empty((await Libraries().AddMusicFolders([new NewMusicFolder(folder)])).Problems);
        TestDatabase.Context.ChangeTracker.Clear();
        var second = await Libraries().AddMusicFolders([new NewMusicFolder(spelled)]);

        Assert.Equal(FolderProblemReason.AlreadyAdded, Assert.Single(second.Problems).Reason);
        Assert.Single(await TestDatabase.Context.MusicLibraries.AsNoTracking().Where(l => l.LibraryPath != "").ToListAsync());
    }

    [Fact]
    public void Normalize_GivesOneSpelling()
    {
        var folder = Path.Combine(_root, "music");
        Directory.CreateDirectory(folder);
        var sep = Path.DirectorySeparatorChar;
        Assert.Equal(folder, LibraryPaths.Normalize(folder + sep));
        Assert.Equal(folder, LibraryPaths.Normalize(_root + sep + sep + "music"));
        Assert.Equal(folder, LibraryPaths.Normalize(Path.Combine(folder, "x", "..")));
        Assert.Equal(folder, LibraryPaths.Normalize(Path.GetRelativePath(Environment.CurrentDirectory, folder)));
        var root = Path.GetPathRoot(folder)!;
        Assert.Equal(root, LibraryPaths.Normalize(root));   // a root keeps its separator
    }

    private async Task RunPathMigration()
    {
        var provider = new ServiceCollection()
            .AddSingleton(TestDatabase.Context)
            .AddLogging()
            .BuildServiceProvider();
        await new NormalizeLibraryPaths().Run(provider, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    [Theory]
    [MemberData(nameof(Spellings))]
    public async Task AnOddlySpelledLibrary_GetsTheNormalPath_AndKeepsEverything(string spelling)
    {
        var folder = MusicFolder(LongFolderName);
        var spelled = Spell(folder, spelling);
        if (spelled == null)
            return;
        var library = await StoredLibrary(spelled);
        await Scan(library);
        var before = await LikeAndListEveryTrack();

        await RunPathMigration();
        await RunPathMigration();   // idempotent

        var stored = await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.LibraryPath != "");
        Assert.Equal(LibraryPaths.Normalize(spelled), stored.LibraryPath);
        var prefix = stored.LibraryPath + Path.DirectorySeparatorChar;
        Assert.All(await TestDatabase.Context.AudioFiles.Where(f => f.FilePath.StartsWith(_root)).Select(f => f.FilePath).ToListAsync(),
            path => Assert.StartsWith(prefix, path));
        await Scan(library);
        await Scan(library);
        AssertSame(before, await Current());
    }

    [Fact]
    public async Task TwoLibraryRowsOfOneFolder_DeleteNoneOfEachOthersTracks()
    {
        var folder = MusicFolder();
        var first = await StoredLibrary(folder);
        var second = await StoredLibrary(folder + Path.DirectorySeparatorChar + Path.DirectorySeparatorChar);
        await Scan(first);
        await Scan(second);
        var before = await LikeAndListEveryTrack();

        await RunPathMigration();
        await Scan(first);
        await Scan(second);
        await Scan(first);

        AssertSame(before, await Current());
        // The first keeps the folder; the second keeps its own spelling (both name one folder)
        var paths = await TestDatabase.Context.MusicLibraries.AsNoTracking().ToDictionaryAsync(l => l.Id, l => l.LibraryPath);
        Assert.Equal(folder, paths[first.Id]);
        Assert.Equal(second.LibraryPath, paths[second.Id]);
    }

    [Fact]
    public async Task AFileThatIsGone_IsStillDeleted()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder + Path.DirectorySeparatorChar + Path.DirectorySeparatorChar);
        await Scan(library);
        var gone = Directory.GetFiles(Path.Combine(folder, "Discovery")).First(DirectoryScanner.IsAudioPath);
        File.Delete(gone);

        await Scan(library);

        var paths = await TestDatabase.Context.AudioFiles.Where(f => f.FilePath.StartsWith(_root)).Select(f => f.FilePath).ToListAsync();
        Assert.Equal(2, paths.Count);
        Assert.DoesNotContain(gone, paths);
    }

    [Fact]
    public async Task AnAlbumFolderThatIsGone_IsStillDeleted()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        Directory.Delete(Path.Combine(folder, "Discovery"), recursive: true);

        await Scan(library);

        var paths = await TestDatabase.Context.AudioFiles.Where(f => f.FilePath.StartsWith(_root)).Select(f => f.FilePath).ToListAsync();
        Assert.Single(paths);
        Assert.All(paths, p => Assert.Contains("Who Discovered Me", p));
    }

    [Fact]
    public async Task AnAlbumFolderLeftEmpty_LosesItsTracks_AndTheRestStays()
    {
        // The user deletes or moves an album's files and leaves its empty folder
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        var kept = await Ours(TestDatabase.Context.Tracks).Where(t => t.AudioFile.FilePath.Contains("Who Discovered Me"))
            .Select(t => t.Id).SingleAsync();
        foreach (var file in Directory.GetFiles(Path.Combine(folder, "Discovery")))
            File.Delete(file);

        await Scan(library);

        Assert.Equal([kept], await Ours(TestDatabase.Context.Tracks).Select(t => t.Id).ToListAsync());
    }

    // Drives and folders that are gone or can't be read: nothing is deleted, one warning names the folder, and the
    // next scan after the drive is back changes nothing.

    private async Task AssertKeptThenBack(MusicLibrary library, Kept before, string folder, Action bringBack)
    {
        AssertSame(before, await Current());
        Assert.Contains(_indexerLog.Warnings, w => w.Contains(folder));
        bringBack();
        _indexerLog.Warnings.Clear();
        await Scan(library);
        AssertSame(before, await Current());
        Assert.Empty(_indexerLog.Warnings);
    }

    [Fact]
    public async Task ALibraryFolderThatIsGone_KeepsItsTracks()
    {
        // A drive not mounted or locked (BitLocker): the folder isn't there
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        var before = await LikeAndListEveryTrack();
        var away = folder + "-away";
        Directory.Move(folder, away);

        await Scan(library);

        await AssertKeptThenBack(library, before, folder, () => Directory.Move(away, folder));
    }

    [Fact]
    public async Task AnEmptyLibraryFolderThatHadTracks_KeepsThem()
    {
        // Linux: a drive not mounted leaves its empty mount folder
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        var before = await LikeAndListEveryTrack();
        var away = folder + "-away";
        Directory.Move(folder, away);
        Directory.CreateDirectory(folder);

        await Scan(library);

        await AssertKeptThenBack(library, before, folder, () =>
        {
            Directory.Delete(folder);
            Directory.Move(away, folder);
        });
    }

    [Fact]
    public async Task ALibraryFolderWithOnlyOtherFiles_KeepsItsTracks()
    {
        // A mount folder with a stray file in it (.DS_Store, a README): still not one audio file
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        var before = await LikeAndListEveryTrack();
        var away = folder + "-away";
        Directory.Move(folder, away);
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, ".DS_Store"), "");

        await Scan(library);

        await AssertKeptThenBack(library, before, folder, () =>
        {
            Directory.Delete(folder, recursive: true);
            Directory.Move(away, folder);
        });
    }

    [Fact]
    public async Task ASubfolderThatCantBeRead_FailsTheScan_AndDeletesNothing()
    {
        if (OperatingSystem.IsWindows())
            return;   // no chmod; access denied on Windows throws the same UnauthorizedAccessException
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await Scan(library);
        var before = await LikeAndListEveryTrack();
        var locked = Path.Combine(folder, "Discovery");
        File.SetUnixFileMode(locked, UnixFileMode.None);
        try
        {
            Directory.GetFiles(locked);
            return;   // root reads it anyway: nothing to prove here
        }
        catch (UnauthorizedAccessException)
        {
        }

        // As ScanWorker runs it: the count first, then the scan. Each fails with one warning that names the folder.
        var scanner = new DirectoryScanner(TestDatabase.Context, _indexerLog);
        await Assert.ThrowsAsync<FolderClosedException>(() => scanner.CountFiles(library));
        Assert.Single(_indexerLog.Warnings, w => w.Contains(folder) && w.Contains("Can't read"));
        _indexerLog.Warnings.Clear();
        // The one listing ScanWorker counts and scans from
        await Assert.ThrowsAsync<FolderClosedException>(() => scanner.ListFiles(library, false, new ListingCount()));
        Assert.Single(_indexerLog.Warnings, w => w.Contains(folder) && w.Contains("Can't read"));
        _indexerLog.Warnings.Clear();
        await Assert.ThrowsAsync<FolderClosedException>(() => Scan(library));
        Assert.Single(_indexerLog.Warnings, w => w.Contains(folder) && w.Contains("Can't read"));
        _indexerLog.Warnings.Clear();
        await Assert.ThrowsAsync<FolderClosedException>(() => Scan(library, incremental: true));
        Assert.Single(_indexerLog.Warnings, w => w.Contains(folder) && w.Contains("Can't read"));

        await AssertKeptThenBack(library, before, folder, () =>
            File.SetUnixFileMode(locked, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute));
    }

    /// <summary>As ScanWorker scans: one listing, counted while it runs, then indexed from that list.</summary>
    private async Task<List<FileInfo>> ScanFromList(MusicLibrary library, Action<List<FileInfo>>? beforeRead = null)
    {
        var context = TestDatabase.Context;
        context.ChangeTracker.Clear();
        library = await context.MusicLibraries.AsNoTracking().FirstAsync(l => l.Id == library.Id);
        var found = new ListingCount();
        var files = await new DirectoryScanner(context, _indexerLog).ListFiles(library, false, found);
        Assert.Equal(files.Count, found.Value);
        beforeRead?.Invoke(files);
        return await IndexFromList(library, files);
    }

    /// <summary>Indexes <paramref name="files"/> as ScanWorker does after its listing (the delete check first).</summary>
    private async Task<List<FileInfo>> IndexFromList(MusicLibrary library, List<FileInfo> files)
    {
        var context = TestDatabase.Context;
        var indexer = Indexer();
        await foreach (var _ in indexer.IndexDirectoryGroups(DirectoryScanner.Group(files).ToAsyncEnumerable(), library,
                           CancellationToken.None))
        {
        }
        await indexer.FinalizeIndexing(library, CancellationToken.None);
        context.ChangeTracker.Clear();
        return files;
    }

    [Fact]
    public async Task TheCountWhileListing_IsTheCountOfFilesTheScanReads()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        var scanner = new DirectoryScanner(TestDatabase.Context, _indexerLog);
        var expected = await scanner.CountFiles(library);
        Assert.True(expected > 0);

        var files = await ScanFromList(library);
        Assert.Equal(expected, files.Count);
        Assert.Equal(expected, await Ours(TestDatabase.Context.Tracks).CountAsync());

        // A rescan with nothing new finds nothing to read
        var again = new ListingCount();
        Assert.Empty(await scanner.ListFiles(library, false, again));
        Assert.Equal(0, again.Value);
    }

    [Fact]
    public async Task ACancelledListing_Throws()
    {
        var library = await StoredLibrary(MusicFolder());
        var scanner = new DirectoryScanner(TestDatabase.Context, _indexerLog);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            scanner.ListFiles(library, false, new ListingCount(), cancelled.Token));
    }

    [Fact]
    public async Task AFolderThatCantBeReached_ListsNothing_AndTheScanDeletesNothing()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await ScanFromList(library);
        var before = await LikeAndListEveryTrack();
        var away = folder + "-away";
        Directory.Move(folder, away);
        _indexerLog.Warnings.Clear();

        var files = await ScanFromList(library);

        Assert.Empty(files);
        Assert.Single(_indexerLog.Warnings, w => w.Contains(folder) && w.Contains("is unreachable"));
        await AssertKeptThenBack(library, before, folder, () => Directory.Move(away, folder));
    }

    [Fact]
    public async Task AFileGoneBetweenTheListingAndItsRead_IsSkipped_AndTheScanGoesOn()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        string? gone = null;
        var files = await ScanFromList(library, list =>
        {
            gone = list[0].FullName;
            File.Delete(gone);
        });

        var paths = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();
        Assert.Equal(files.Count - 1, paths.Count);
        Assert.DoesNotContain(gone, paths);
        // ATL reads a missing file as a track without audio: one warning, no retries. It is stored as a skipped file,
        // which the next scan's DeleteMissingTracks removes, as for any file gone from the folder.
        Assert.Single(_indexerLog.Warnings, w => w.Contains(gone!) && w.Contains("no audio"));
    }

    /// <summary>Makes <paramref name="folder"/> unreadable; false where that proves nothing (Windows, or root).</summary>
    private static bool Lock(string folder)
    {
        if (OperatingSystem.IsWindows()) return false;
        File.SetUnixFileMode(folder, UnixFileMode.None);
        try
        {
            Directory.GetFiles(folder);
            return false;   // root reads it anyway
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private static void Unlock(string folder) =>
        File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);

    [SkippableFact]
    public async Task AFirstScan_ListsTheFolderOnce()
    {
        Skip.If(OperatingSystem.IsWindows(), "A folder is locked with Unix permissions");
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        var locked = Path.Combine(folder, "Who Discovered Me");
        var proves = false;

        // After the scanner's listing, a subfolder can't be read: a second listing (the delete check) would throw.
        // Its files are left out of the reading, which this test isn't about.
        await ScanFromList(library, files =>
        {
            proves = Lock(locked);
            files.RemoveAll(f => f.DirectoryName == locked);
        });
        Unlock(locked);
        if (!proves) return;

        Assert.DoesNotContain(_indexerLog.Warnings, w => w.Contains("Can't read"));
        var paths = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();
        Assert.Contains(paths, p => p.Contains("Discovery" + Path.DirectorySeparatorChar));
    }

    [Fact]
    public async Task AFirstScanStoppedAfterSavingSomeFiles_TheNextOneDeletesWhatIsGone()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        // Stopped after its first batch: only one album was saved
        var listed = await new DirectoryScanner(TestDatabase.Context, _indexerLog).ListFiles(library, false);
        await IndexFromList(library, listed.Where(f => f.DirectoryName!.EndsWith("Discovery")).ToList());
        var saved = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();
        Assert.NotEmpty(saved);

        File.Delete(saved[0]);
        await ScanFromList(library);

        var paths = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();
        Assert.DoesNotContain(saved[0], paths);
        Assert.Contains(paths, p => p.Contains("Who Discovered Me"));
    }

    [Fact]
    public async Task ARescan_DeletesARemovedFile()
    {
        var folder = MusicFolder();
        var library = await StoredLibrary(folder);
        await ScanFromList(library);
        var before = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();

        File.Delete(before[0]);
        await ScanFromList(library);

        var after = await Ours(TestDatabase.Context.Tracks).Select(t => t.AudioFile.FilePath).ToListAsync();
        Assert.Equal(before.Count - 1, after.Count);
        Assert.DoesNotContain(before[0], after);
    }

    [Fact]
    public async Task AFolderWithOnlySkippedFiles_StillHasThemChecked()
    {
        var folder = Path.Combine(_root, "no-audio");
        Directory.CreateDirectory(folder);
        var broken = Path.Combine(folder, "broken.flac");
        await File.WriteAllTextAsync(broken, "not audio");
        var library = await StoredLibrary(folder);
        await ScanFromList(library);
        Assert.True(await TestDatabase.Context.SkippedFiles.AnyAsync(f => f.LibraryId == library.Id));

        File.Delete(broken);
        await ScanFromList(library);

        Assert.False(await TestDatabase.Context.SkippedFiles.AnyAsync(f => f.LibraryId == library.Id));
    }
}
