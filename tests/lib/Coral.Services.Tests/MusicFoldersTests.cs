using Coral.Database;
using Coral.Database.Models;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Adding music folders, all or none, and changing one. On a database file, as the server has it.</summary>
public sealed class MusicFoldersTests : IDisposable
{
    private readonly string _root = LibraryPaths.Normalize(Directory.CreateDirectory(
        Path.Combine(Path.GetTempPath(), $"coral-music-folders-{Guid.NewGuid():N}")).FullName);

    private readonly ScanChannel _scans = new();

    public MusicFoldersTests()
    {
        using var db = Database();
        db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_root, recursive: true);
    }

    private CoralDbContext Database() =>
        new(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite($"Data Source={Path.Combine(_root, "coral.db")}").Options);

    private LibraryService Service(CoralDbContext db) => new(db, _scans, Substitute.For<ILogger<LibraryService>>(),
        Substitute.For<IEmbeddingService>(), Substitute.For<IAlbumMappingHelper>(), Substitute.For<IFavoritedMappingHelper>());

    private string Folder(string name) => Directory.CreateDirectory(Path.Combine(_root, name)).FullName;

    private async Task<AddFoldersResult> Add(params string[] paths)
    {
        await using var db = Database();
        return await Service(db).AddMusicFolders(paths.Select(p => new NewMusicFolder(p)).ToList());
    }

    private async Task<List<MusicLibrary>> Stored()
    {
        await using var db = Database();
        return await db.MusicLibraries.AsNoTracking().OrderBy(l => l.LibraryPath).ToListAsync();
    }

    private List<ScanJob> Queued()
    {
        var jobs = new List<ScanJob>();
        while (_scans.GetReader().TryRead(out var job)) jobs.Add(job);
        return jobs;
    }

    [Fact]
    public async Task AllFolders_AreAddedWithTheirChoice_AndScanned()
    {
        await using var db = Database();
        var added = await Service(db).AddMusicFolders([
            new NewMusicFolder(Folder("b"), AlbumsWithoutName.UnknownAlbum), new NewMusicFolder(Folder("a"))]);

        Assert.Empty(added.Problems);
        Assert.Equal([Path.Combine(_root, "b"), Path.Combine(_root, "a")], added.Libraries.Select(l => l.LibraryPath));
        Assert.Equal([AlbumsWithoutName.FolderName, AlbumsWithoutName.UnknownAlbum], (await Stored()).Select(l => l.AlbumsWithoutName));
        Assert.Equal(added.Libraries.Select(l => l.Id), Queued().Select(j => j.Library.Id));
    }

    [Fact]
    public async Task OneBadFolder_AndNoneIsAdded_EachWithItsReason()
    {
        var music = Folder("music");
        var inner = Folder("music/inner");
        var parent = Folder("other");
        var child = Folder("other/child");
        await Add(music, child);
        Queued();
        var good = Folder("good");
        var goodInner = Folder("good/inner");
        var missing = Path.Combine(_root, "missing");

        var added = await Add(good, missing, music, inner, parent, good, goodInner);

        Assert.Empty(added.Libraries);
        Assert.Equal([child], added.Problems[3].Folders);
        Assert.Equal([
            new FolderProblem(missing, FolderProblemReason.NotFound, "That folder doesn't exist on the server."),
            new FolderProblem(music, FolderProblemReason.AlreadyAdded, "That folder has already been added."),
            new FolderProblem(inner, FolderProblemReason.InsideMusicFolder, $"This folder is inside {music}. Coral already has that folder."),
            new FolderProblem(parent, FolderProblemReason.ContainsMusicFolder, $"Coral already has {child}, which is inside this folder."),
            new FolderProblem(good, FolderProblemReason.Repeated, "This folder is in the list twice."),
            new FolderProblem(goodInner, FolderProblemReason.InsideMusicFolder, $"This folder is inside {good}, which is also in the list."),
        ], added.Problems.Select(p => p with { Folders = null }));
        Assert.Equal(2, (await Stored()).Count);
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AFolderWithFoldersInside_IsAdded_WhenAllOfThemAreNamed()
    {
        var parent = Folder("parent");
        string[] inside = [Folder("parent/House"), Folder("parent/Techno")];
        await Add(inside);
        Queued();
        async Task<AddFoldersResult> Combine(params string[]? with)
        {
            await using var db = Database();
            return await Service(db).AddMusicFolders([new NewMusicFolder(parent, CombineWith: with)]);
        }

        foreach (var with in new[] { null, new[] { inside[0] } })
        {
            var problem = Assert.Single((await Combine(with)).Problems);
            Assert.Equal((FolderProblemReason.ContainsMusicFolder, "Coral already has 2 folders inside this folder."), (problem.Reason, problem.Message));
            Assert.Equal(inside, problem.Folders);
        }
        Assert.Empty(Queued());

        var added = await Combine(inside);
        Assert.Empty(added.Problems);
        // The folders inside stay until its first scan
        Assert.Equal([parent, .. inside], (await Stored()).Select(l => l.LibraryPath));
        Assert.Equal(added.Libraries[0].Id, Assert.Single(Queued()).Library.Id);
    }

    [Fact]
    public async Task OverlappingFoldersInside_AreRefused_AndNothingChanges()
    {
        var parent = Folder("parent");
        string[] inside = [Folder("parent/House"), Folder("parent/House/Deep")];
        // Only an older Coral added both
        await using (var db = Database())
        {
            db.MusicLibraries.AddRange(inside.Select(p => new MusicLibrary
            {
                LibraryPath = p, AudioFiles = [new AudioFile { FilePath = Path.Combine(p, "1.flac"), AudioMetadata = new AudioMetadata { Codec = "FLAC" } }],
            }));
            await db.SaveChangesAsync();
        }
        async Task<List<string>> All()
        {
            await using var db = Database();
            return await db.AudioFiles.OrderBy(f => f.FilePath).Select(f => $"{f.Id} {f.FilePath} {f.Library.LibraryPath}").ToListAsync();
        }
        var before = await All();

        foreach (var with in new[] { null, inside })
        {
            await using var db = Database();
            var problem = Assert.Single((await Service(db).AddMusicFolders([new NewMusicFolder(parent, CombineWith: with)])).Problems);
            Assert.Equal(new FolderProblem(parent, FolderProblemReason.ContainsMusicFolder, $"Coral already has {inside[0]}, which is inside this folder."), problem);
        }
        Assert.Equal(inside, (await Stored()).Select(l => l.LibraryPath));
        Assert.Equal(before, await All());
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AClosedFolder_IsAProblem()
    {
        if (System.OperatingSystem.IsWindows()) return;
        var closed = Folder("closed");
        File.SetUnixFileMode(closed, UnixFileMode.None);
        try
        {
            try
            {
                Directory.GetFiles(closed);
                return;   // root reads it anyway
            }
            catch (UnauthorizedAccessException)
            {
            }
            var problem = Assert.Single((await Add(closed)).Problems);
            Assert.Equal(new FolderProblem(closed, FolderProblemReason.CantOpen, "Coral can’t open this folder."), problem);
        }
        finally
        {
            File.SetUnixFileMode(closed, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
    }

    [Fact]
    public async Task TheSameCallManyTimesAtOnce_AddsTheFoldersOnce()
    {
        var a = Folder("a");
        var b = Folder("b");

        var calls = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() => Add(a, b))));

        Assert.Single(calls, c => c.Problems.Count == 0);
        Assert.All(calls.Where(c => c.Problems.Count > 0), c => Assert.All(c.Problems, p => Assert.Equal(FolderProblemReason.AlreadyAdded, p.Reason)));
        Assert.Equal(2, (await Stored()).Count);
        Assert.Equal(2, Queued().Count);
    }

    [Fact]
    public async Task WhenCoralAsksAboutTheGpu_EveryScanWaits_AndItIsAskedOnceForAll()
    {
        await using var db = Database();
        var asked = new List<string>();
        var folders = new[] { Folder("a"), Folder("b") };

        var added = await Service(db).AddMusicFolders(folders.Select(f => new NewMusicFolder(f)).ToList(), paths =>
        {
            asked.AddRange(paths);
            return true;
        });

        Assert.True(added.ScansHeld);
        Assert.Equal(folders, asked);
        Assert.All(await Stored(), l => Assert.True(l.ScanHeld));
        Assert.Empty(Queued());
    }

    [Fact]
    public async Task AChangedChoice_QueuesOneRegroup_TheSameChoiceNone()
    {
        var library = (await Add(Folder("a"))).Libraries[0];
        Queued();
        await using var db = Database();
        var service = Service(db);

        Assert.True(await service.SetAlbumsWithoutName(library.Id, AlbumsWithoutName.FolderName));
        Assert.Empty(Queued());
        Assert.True(await service.SetAlbumsWithoutName(library.Id, AlbumsWithoutName.UnknownAlbum));
        Assert.True(await service.SetAlbumsWithoutName(library.Id, AlbumsWithoutName.UnknownAlbum));

        Assert.Equal(ScanType.Regroup, Assert.Single(Queued()).Type);
        var stored = Assert.Single(await Stored());
        Assert.Equal(AlbumsWithoutName.UnknownAlbum, stored.AlbumsWithoutName);
        Assert.True(stored.AlbumNamesPending);
        Assert.False(await service.SetAlbumsWithoutName(Guid.NewGuid(), AlbumsWithoutName.UnknownAlbum));
    }

    [Fact]
    public async Task MergedArtistNames_RegroupOnlyTheFoldersWhoseUnknownAlbumsChange()
    {
        var changes = (await Add(Folder("a"))).Libraries[0];
        var stays = (await Add(Folder("b"))).Libraries[0];
        Queued();
        await using var db = Database();
        Track UnknownTrack(MusicLibrary library, string artist)
        {
            var name = new Artist { Id = Guid.NewGuid(), Name = artist };
            var role = new ArtistWithRole { Id = Guid.NewGuid(), Artist = name, Role = ArtistRole.Main };
            return new Track
            {
                Id = Guid.NewGuid(), Title = artist, ArtistTag = artist, OwnGroupKey = UnknownAlbum.GroupKey(artist),
                Artists = [role],
                Album = new Album { Id = Guid.NewGuid(), Name = UnknownAlbum.Name, AlbumArtistTag = artist, GroupKey = UnknownAlbum.GroupKey(artist), Artists = [role] },
                AudioFile = new AudioFile
                {
                    Id = Guid.NewGuid(), FilePath = Path.Combine(library.LibraryPath, artist + ".flac"), LibraryId = library.Id,
                    AudioMetadata = new AudioMetadata { Id = Guid.NewGuid(), Codec = "FLAC" },
                },
            };
        }
        var dj = UnknownTrack(changes, "DJ Zana");
        var other = UnknownTrack(changes, "Dj Zana");
        db.Tracks.AddRange(dj, other, UnknownTrack(stays, "Bo"));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var names = new ArtistNamesService(db, new ArtistListService(db), _scans, Substitute.For<ILogger<ArtistNamesService>>());

        var merged = await names.Merge(dj.Artists[0].ArtistId, [other.Artists[0].ArtistId]);

        Assert.Equal(ArtistNamesOutcome.Done, merged.Outcome);
        var job = Assert.Single(Queued());
        Assert.Equal((ScanType.Regroup, changes.Id), (job.Type, job.Library.Id));
        Assert.Equal([changes.Id], (await Stored()).Where(l => l.AlbumNamesPending).Select(l => l.Id));
    }
}
