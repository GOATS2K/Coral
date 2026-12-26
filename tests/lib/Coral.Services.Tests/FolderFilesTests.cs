using Coral.Services.Indexer;
using Microsoft.Extensions.Time.Testing;
using Xunit;
using OperatingSystem = System.OperatingSystem;

namespace Coral.Services.Tests;

/// <summary>The listing a scan and the count before adding a folder share, the count, and list-directories.</summary>
public sealed class FolderFilesTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    private readonly string _root = LibraryPaths.Normalize(Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"coral-folder-files-{Guid.NewGuid():N}")).FullName);

    private readonly List<string> _closed = [];

    public void Dispose()
    {
        foreach (var folder in _closed)
            File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        Directory.Delete(_root, recursive: true);
    }

    private string Music(string folder, int files)
    {
        var path = Directory.CreateDirectory(Path.Combine(_root, folder)).FullName;
        for (var i = 0; i < files; i++)
            File.WriteAllBytes(Path.Combine(path, $"{i}.flac"), []);
        File.WriteAllBytes(Path.Combine(path, "cover.jpg"), []);
        return path;
    }

    /// <summary>Closes a folder to this user. False where that can't be done (Windows, or root).</summary>
    private bool Close(string folder)
    {
        if (OperatingSystem.IsWindows()) return false;
        File.SetUnixFileMode(folder, UnixFileMode.None);
        _closed.Add(folder);
        try
        {
            Directory.GetFiles(folder);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private List<string> All() => FolderFiles.All(_root, CancellationToken.None).Select(f => f.FullName).ToList();

    private static async Task<FolderCount> Finish(FolderCounter counter, string path)
    {
        using var timeout = new CancellationTokenSource(Timeout);
        while (true)
        {
            var count = counter.Ask(path);
            if (count.Done) return count;
            await Task.Delay(10, timeout.Token);
        }
    }

    [Fact]
    public void All_ListsWhatDotNetLists_AlsoHiddenAndLinked()
    {
        Music("Album/CD1", 3);
        Music(".hidden", 2);
        Music("Loose", 1);
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(_root, "link"), Path.Combine(_root, "Album"));
            File.CreateSymbolicLink(Path.Combine(_root, "broken.flac"), Path.Combine(_root, "nothing"));
        }

        // The listing before this one: every file under the folder, folders by breadth
        Assert.Equal(new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories).Select(f => f.FullName).ToList(), All());
    }

    [Fact]
    public void AFolderDeletedWhileItLists_IsSkipped_AsDotNetDoes()
    {
        List<string> ListAndDelete(Func<IEnumerable<FileInfo>> list)
        {
            Music(".", 1);
            Music("Kept", 2);
            var deleted = Music("Zz/Deleted", 3);
            var files = new List<string>();
            foreach (var file in list())
            {
                // Found already, and not opened yet
                if (file.DirectoryName == Path.Combine(_root, "Kept") && Directory.Exists(deleted))
                    Directory.Delete(Path.GetDirectoryName(deleted)!, recursive: true);
                files.Add(file.FullName);
            }
            return files;
        }

        // The listing before this one
        var expected = ListAndDelete(() => new DirectoryInfo(_root).EnumerateFiles("*", SearchOption.AllDirectories));
        Assert.Equal(5, expected.Count);
        Assert.Equal(expected, ListAndDelete(() => FolderFiles.All(_root, CancellationToken.None)));
    }

    [Fact]
    public void AFolderDeletedWhileACountRuns_IsSkipped()
    {
        Music("A", 2);
        Music("B", 3);

        var found = FolderFiles.AllForACount(_root, () =>
        {
            if (Directory.Exists(Path.Combine(_root, "A"))) Directory.Delete(Path.Combine(_root, "A"), recursive: true);
        }, CancellationToken.None).ToList();

        Assert.Equal(4, found.Count);
    }

    /// <summary>
    /// A drive that goes away takes the music folder with it, or leaves its empty mount folder (Linux). Every folder
    /// not opened yet then looks deleted, and the scan would delete its tracks.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void ADriveGoneWhileItLists_EndsTheListing(bool count, bool leavesMountFolder)
    {
        Music("A", 2);
        Music("B", 2);
        Music("C/CD1", 2);
        var away = _root + "-away";
        var found = new List<string>();

        void Unplug()
        {
            if (Directory.Exists(away)) return;
            Directory.Move(_root, away);
            if (leavesMountFolder) Directory.CreateDirectory(_root);
        }

        try
        {
            var closed = Assert.Throws<FolderClosedException>(() =>
            {
                var files = count
                    ? FolderFiles.AllForACount(_root, () => { if (found.Count > 0) Unplug(); }, CancellationToken.None)
                    : FolderFiles.All(_root, CancellationToken.None);
                foreach (var file in files)
                {
                    found.Add(file.FullName);
                    if (!count) Unplug();
                }
            });
            Assert.Equal($"Coral can’t open {_root}.", closed.Message);
            Assert.NotEmpty(found);   // half a list, with music in it
        }
        finally
        {
            if (Directory.Exists(away))
            {
                if (Directory.Exists(_root)) Directory.Delete(_root);
                Directory.Move(away, _root);
            }
        }
    }

    [Fact]
    public void TheMusicFolderItselfGone_EndsTheListing() =>
        Assert.Throws<FolderClosedException>(() => FolderFiles.All(Path.Combine(_root, "nothing"), CancellationToken.None).ToList());

    [Fact]
    public void ACount_FindsTheFirstAlbum_BeforeItOpenedEveryArtist()
    {
        for (var artist = 0; artist < 20; artist++)
            Music($"Artist {artist}/Album", 2);
        var opened = 0;

        var files = FolderFiles.AllForACount(_root, () => opened++, CancellationToken.None).Select(f => new { f.FullName, opened }).ToList();

        Assert.Equal(2, files[0].opened);   // the root and one artist
        Assert.Equal(All().Order(StringComparer.Ordinal), files.Select(f => f.FullName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task AClosedFolder_EndsTheListingAndTheCount_AndIsNamed()
    {
        Music(".", 4);
        var closed = Music("Zz/Closed", 1);
        if (!Close(closed)) return;

        Assert.Equal($"Coral can’t open {closed}.", Assert.Throws<FolderClosedException>(All).Message);
        using var counter = new FolderCounter();
        Assert.Equal(new FolderCount(_root, 4, Done: true, $"Coral can’t open {closed}."), await Finish(counter, _root));
    }

    [Theory]
    [InlineData("System Volume Information")]
    [InlineData("$RECYCLE.BIN")]
    [InlineData("lost+found")]
    public async Task AClosedSystemFolder_IsSkipped(string name)
    {
        Music("Open", 4);
        if (!Close(Music(name, 1))) return;

        Assert.Equal(5, All().Count);
        using var counter = new FolderCounter();
        Assert.Equal(new FolderCount(_root, 4, Done: true, null), await Finish(counter, _root));
    }

    [Fact]
    public async Task Count_IsTheScansOwn_AndStaysAfterItEnded()
    {
        Music("A", 30);
        Music("B/C", 12);
        using var counter = new FolderCounter();
        Assert.Equal(new FolderCount(_root, 42, Done: true, null), await Finish(counter, _root));
        Music("D", 5);
        Assert.Equal(42, counter.Ask(_root).Found);
    }

    [Fact]
    public async Task AFinishedCount_IsForgotten_WhenNobodyAsks()
    {
        Music("A", 3);
        var time = new FakeTimeProvider();
        using var counter = new FolderCounter(TimeSpan.FromSeconds(10), keepFor: TimeSpan.FromMinutes(1), time);
        Assert.Equal(3, (await Finish(counter, _root)).Found);
        Music("B", 4);
        time.Advance(TimeSpan.FromMinutes(1.1));
        // Counted again: asked for at once, it can still say 0
        Assert.Equal(7, (await Finish(counter, _root)).Found);
    }

    [Theory]
    [InlineData("nothing-here")]
    [InlineData("\0")]
    public async Task Count_OfNoFolder_SaysSo(string name)
    {
        using var counter = new FolderCounter();
        var count = await Finish(counter, _root + Path.DirectorySeparatorChar + name);
        Assert.Equal(MusicFolderChecks.NotFound, count.Error);
        Assert.Equal(0, count.Found);
    }

    [Fact]
    public async Task Count_Grows_AndStopsWhenNobodyAsks()
    {
        foreach (var album in new[] { "A", "B", "C" })
            Music(album, 1);
        var time = new FakeTimeProvider();
        var listings = 0;
        var firstAlbumRead = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var goOn = new ManualResetEventSlim();

        // The count's own listing, which waits after its second folder: the root, and the first album
        IEnumerable<FileInfo> Held(string root, Action afterEachFolder, CancellationToken stop)
        {
            Interlocked.Increment(ref listings);
            var read = 0;
            return FolderFiles.AllForACount(root, () =>
            {
                if (++read == 2)
                {
                    firstAlbumRead.TrySetResult();
                    goOn.Wait(Timeout, CancellationToken.None);
                }
                afterEachFolder();
            }, stop);
        }

        var stopAfter = TimeSpan.FromSeconds(10);
        using var counter = new FolderCounter(stopAfter, keepFor: TimeSpan.FromMinutes(1), time, Held);
        counter.Ask(_root);
        await firstAlbumRead.Task.WaitAsync(Timeout);
        Assert.Equal(new FolderCount(_root, 1, Done: false, null), counter.Ask(_root));

        // Nobody asks: it stops by itself, and the next request starts again
        time.Advance(stopAfter * 1.1);
        goOn.Set();
        using var timeout = new CancellationTokenSource(Timeout);
        while (counter.Running > 0)
            await Task.Delay(5, timeout.Token);
        Assert.Equal(3, (await Finish(counter, _root)).Found);
        Assert.Equal(2, listings);
    }

    [Fact]
    public async Task ListDirectories_SortsByName_AndSaysWhyThereIsNoList()
    {
        Music("beta", 0);
        Music("Alpha", 0);
        Music("gamma", 0);
        var service = new FileSystemService();

        var listing = await service.GetDirectoriesInPath(_root);
        Assert.Null(listing.Problem);
        Assert.Equal(["Alpha", "beta", "gamma"], listing.Folders.Select(f => Path.GetFileName(f)!));
        Assert.Equal(FolderProblemReason.NotFound, (await service.GetDirectoriesInPath(Path.Combine(_root, "no"))).Problem?.Reason);
        Assert.Empty((await service.GetDirectoriesInPath(Path.Combine(_root, "beta"))).Folders);
        if (Close(Path.Combine(_root, "gamma")))
            Assert.Equal(FolderProblemReason.CantOpen, (await service.GetDirectoriesInPath(Path.Combine(_root, "gamma"))).Problem?.Reason);
    }

    [Theory]
    [InlineData("C:", true, @"C:\")]
    [InlineData("d: ", true, @"d:\")]
    [InlineData(@"C:\", true, @"C:\")]
    [InlineData(@"C:Music", true, "C:Music")]
    [InlineData("C:", false, "C:")]
    public void WholeDrive_IsTheDrivesRoot(string path, bool windows, string expected) =>
        Assert.Equal(expected, LibraryPaths.WholeDrive(path, windows));

    [Fact]
    public void IsInside_IsAboutFolders_NotLetters()
    {
        var music = Path.Combine(_root, "music");
        Assert.True(LibraryPaths.IsInside(Path.Combine(music, "a", "b"), music));
        Assert.True(LibraryPaths.IsInside(music, Path.GetPathRoot(music)!));
        Assert.False(LibraryPaths.IsInside(music, music));
        Assert.False(LibraryPaths.IsInside(music + "-old", music));
        Assert.False(LibraryPaths.IsInside(_root, music));
    }
}
