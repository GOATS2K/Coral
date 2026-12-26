using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>A folder's first scan takes in the music folders inside it (TakeInFoldersInside).</summary>
public partial class IndexerServiceTests
{
    private async Task<MusicLibrary> Stored(string path, AlbumsWithoutName choice = AlbumsWithoutName.FolderName)
    {
        var library = new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = path, AlbumsWithoutName = choice };
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        return library;
    }

    /// <summary>A scan as ScanWorker runs it. False: a drive is away, and nothing was scanned.</summary>
    private async Task<bool> WorkerScan(MusicLibrary library)
    {
        var db = TestDatabase.Context;
        db.ChangeTracker.Clear();
        var services = CreateServices();
        var loaded = (await db.MusicLibraries.FindAsync(library.Id))!;
        if (await services.IndexerService.TakeInFoldersInside(loaded)) return false;
        // The files are listed before the index is read, so a folder spelled in another case has its files read again
        var files = await services.DirectoryScanner.ListFiles(loaded, false);
        await foreach (var _ in services.IndexerService.IndexDirectoryGroups(DirectoryScanner.Group(files).ToAsyncEnumerable(), loaded, default)) { }
        await services.IndexerService.FinalizeIndexing(loaded, default);
        db.ChangeTracker.Clear();
        return true;
    }

    private Task<MusicLibrary?> Row(MusicLibrary library) =>
        TestDatabase.Context.MusicLibraries.AsNoTracking().SingleOrDefaultAsync(l => l.Id == library.Id);

    private Task<int> FilesIn(MusicLibrary library) => TestDatabase.Context.AudioFiles.CountAsync(f => f.LibraryId == library.Id);

    /// <summary>Everything that belongs to the tracks under a folder, as text.</summary>
    private async Task<string> Belongings(string folder)
    {
        var db = TestDatabase.Context;
        var tracks = await db.Tracks.AsNoTracking().Where(t => t.AudioFile.FilePath.StartsWith(folder)).OrderBy(t => t.Id)
            .Select(t => new { t.Id, t.Title, t.CreatedAt, t.AlbumId, AlbumAt = t.Album.CreatedAt, t.AudioFileId, t.AudioFile.FilePath, t.AudioFile.UpdatedAt }).ToListAsync();
        var ids = tracks.Select(t => t.Id).ToList();
        var albums = tracks.Select(t => t.AlbumId).ToList();
        var lines = tracks.Select(t => t.ToString()!)
            .Concat((await db.TrackPlays.AsNoTracking().Where(p => ids.Contains(p.TrackId)).OrderBy(p => p.Id).ToListAsync()).Select(p => $"play {p.Id} {p.UserId} {p.TrackId} {p.PlayedAt:O} {p.PlaylistId}"))
            .Concat((await db.PlaylistTracks.AsNoTracking().Where(p => ids.Contains(p.TrackId)).OrderBy(p => p.Id).ToListAsync()).Select(p => $"row {p.Id} {p.PlaylistId} {p.Position} {p.TrackId}"))
            .Concat((await db.FavoriteAlbums.IgnoreQueryFilters().AsNoTracking().Where(f => albums.Contains(f.AlbumId)).OrderBy(f => f.Id).ToListAsync()).Select(f => $"album {f.Id} {f.UserId} {f.AlbumId}"))
            .Concat((await db.ExcludedTracks.IgnoreQueryFilters().AsNoTracking().Where(e => ids.Contains(e.TrackId)).OrderBy(e => e.Id).ToListAsync()).Select(e => $"hidden {e.Id} {e.UserId} {e.TrackId}"))
            .Concat((await db.TagOverrides.AsNoTracking().Where(o => ids.Contains(o.TrackId)).OrderBy(o => o.Id).ToListAsync()).Select(o => $"tag {o.Id} {o.TrackId} {o.Key} {o.Value}"))
            .Concat((await db.SkippedFiles.AsNoTracking().Where(f => f.FilePath.StartsWith(folder)).OrderBy(f => f.Id).ToListAsync()).Select(f => $"skipped {f.Id} {f.FilePath} {f.ModifiedAt:O}"));
        return string.Join("\n", lines);
    }

    [Fact]
    public async Task Combine_KeepsEverythingOfTwoFoldersInside_AndReadsTheRest()
    {
        var db = TestDatabase.Context;
        var (one, two) = (TestDatabase.SignIn("combine-one"), TestDatabase.SignIn("combine-two"));
        var root = NewFolder();
        var house = await Song(Path.Combine(root, "House"), "House Album", "House Artist", "First");
        var second = await Song(Path.Combine(root, "House"), "House Album", "House Artist", "Second", 1);
        var techno = await Song(Path.Combine(root, "Techno"), "Techno Album", "Techno Artist", "Third");
        await File.WriteAllBytesAsync(Path.Combine(root, "House", "empty.flac"), []);
        await File.WriteAllTextAsync(Path.Combine(root, "House", "House Album.cue"), "FILE \"First.flac\" WAVE");
        var inside = new[] { await Added(Path.Combine(root, "House")), await Added(Path.Combine(root, "Techno")) };
        var added = await Song(Path.Combine(root, "New"), "New Album", "New Artist", "Fourth");
        var (first, other, third) = (await TrackAt(house), await TrackAt(second), await TrackAt(techno));
        var list = await ListOf(one, PlaylistType.Normal, third.Id, first.Id, third.Id);
        await ListOf(two, PlaylistType.LikedSongs, first.Id);
        db.TrackPlays.AddRange(new TrackPlay { UserId = one, TrackId = first.Id, PlayedAt = DateTime.UtcNow, PlaylistId = list.Id },
            new TrackPlay { UserId = two, TrackId = third.Id, PlayedAt = DateTime.UtcNow, SeedTrackId = first.Id });
        db.FavoriteAlbums.Add(new FavoriteAlbum { UserId = two, AlbumId = first.AlbumId });
        db.ExcludedTracks.Add(new ExcludedTrack { UserId = two, TrackId = other.Id });
        db.TagOverrides.Add(new TagOverride { TrackId = other.Id, Key = TagKeys.Title, Value = "In Coral", FileValue = "Second" });
        await db.SaveChangesAsync();
        var (before, files) = (await Belongings(root), FilesOf(root));
        Assert.Contains("skipped", before);
        var music = await Stored(root);

        Assert.True(await WorkerScan(music));

        Assert.Equal(before, string.Join("\n", (await Belongings(root)).Split('\n').Where(l => !l.Contains("Fourth"))));
        Assert.Equal(files, FilesOf(root));
        Assert.Equal("Fourth", (await TrackAt(added)).Title);
        Assert.Equal(4, await FilesIn(music));
        foreach (var library in inside) Assert.Null(await Row(library));

        // Nothing is read or changed by the next scan
        Assert.True(await WorkerScan(music));
        Assert.Equal(4, await FilesIn(music));
        Assert.Equal(first.Id, (await TrackAt(house)).Id);
    }

    [Fact]
    public async Task Combine_AFailureHalfway_LeavesBothFolders()
    {
        var db = TestDatabase.Context;
        var root = NewFolder();
        await Song(Path.Combine(root, "House"), "Fail Album", "Fail Artist", "One");
        var house = await Added(Path.Combine(root, "House"));
        await db.MusicLibraries.Where(l => l.Id == house.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.AlbumJoinsPending, true));
        var music = await Stored(root);
        await db.Database.ExecuteSqlRawAsync("CREATE TRIGGER combine_fails BEFORE DELETE ON MusicLibraries BEGIN SELECT RAISE(ABORT, 'stopped'); END");
        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => WorkerScan(music));
        }
        finally
        {
            await db.Database.ExecuteSqlRawAsync("DROP TRIGGER combine_fails");
        }

        Assert.Equal((1, 0), (await FilesIn(house), await FilesIn(music)));
        Assert.False((await Row(music))!.AlbumJoinsPending);
        Assert.True(await WorkerScan(music));
        Assert.Equal(1, await FilesIn(music));
    }

    [Fact]
    public async Task Combine_UnfinishedWorkGoesAlong_IntoTheSameScan()
    {
        var root = NewFolder();
        await Song(Path.Combine(root, "House"), "Marks Album", "Marks Artist", "One");
        var house = await Added(Path.Combine(root, "House"));
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == house.Id).ExecuteUpdateAsync(s => s
            .SetProperty(l => l.LooseFilesPending, true).SetProperty(l => l.AlbumJoinsPending, true).SetProperty(l => l.AlbumNamesPending, true));
        var music = await Stored(root);

        TestDatabase.Context.ChangeTracker.Clear();
        var loaded = (await TestDatabase.Context.MusicLibraries.FindAsync(music.Id))!;
        Assert.False(await CreateServices().IndexerService.TakeInFoldersInside(loaded));
        Assert.True(loaded is { LooseFilesPending: true, AlbumJoinsPending: true, AlbumNamesPending: true });
        // Saved with the move: a stop here loses none of them
        Assert.True(await Row(music) is { LooseFilesPending: true, AlbumJoinsPending: true, AlbumNamesPending: true });
        await ScanLibrary(CreateServices(), loaded);
        Assert.True(await Row(music) is { LooseFilesPending: false, AlbumJoinsPending: false, AlbumNamesPending: false });
    }

    [Fact]
    public async Task Combine_AnotherSpellingOfTheFolder_KeepsTheTrack_AndItsTagsInCoral()
    {
        var db = TestDatabase.Context;
        var root = NewFolder();
        var file = await Song(Path.Combine(root, "House"), "Case Album", "Case Artist", "In the file");
        var house = await Added(Path.Combine(root, "House"));
        var track = await TrackAt(file);
        db.TagOverrides.Add(new TagOverride { TrackId = track.Id, Key = TagKeys.Title, Value = "In Coral", FileValue = "In the file" });
        await db.SaveChangesAsync();
        // As Windows and macOS have it when the folder was added as "HOUSE"
        await db.AudioFiles.Where(f => f.LibraryId == house.Id).ExecuteUpdateAsync(s => s.SetProperty(f => f.FilePath, file.Replace("House", "HOUSE")));
        var music = await Stored(root);

        Assert.True(await WorkerScan(music));

        var now = await TrackAt(file);
        Assert.Equal((track.Id, "In Coral"), (now.Id, now.Title));
        Assert.Equal(1, await FilesIn(music));
        Assert.Equal("In Coral", (await db.TagOverrides.AsNoTracking().SingleAsync(o => o.TrackId == track.Id)).Value);
    }

    [Fact]
    public async Task Combine_AlbumsWithoutAName_FollowTheNewChoice_WhenTheirFilesAreReadAgain()
    {
        var db = TestDatabase.Context;
        var root = NewFolder();
        var one = await Loose(Path.Combine(root, "House"), "1.flac", "Ana", "One");
        var two = await Loose(Path.Combine(root, "House"), "2.flac", "Bo", "Two");
        await Added(Path.Combine(root, "House"));
        var music = await Stored(root, AlbumsWithoutName.UnknownAlbum);
        async Task<List<AlbumsWithoutName?>> Grouped() => [(await TrackAt(one)).GroupedBy, (await TrackAt(two)).GroupedBy];

        Assert.True(await WorkerScan(music));
        Assert.Equal([AlbumsWithoutName.FolderName, AlbumsWithoutName.FolderName], await Grouped());

        File.SetLastWriteTimeUtc(one, DateTime.UtcNow.AddMinutes(-5));
        Assert.True(await WorkerScan(music));
        Assert.Equal(AlbumsWithoutName.UnknownAlbum, (await Grouped())[0]);

        // The other choice, and then the first one again
        foreach (var choice in new[] { AlbumsWithoutName.FolderName, AlbumsWithoutName.UnknownAlbum })
        {
            await db.MusicLibraries.Where(l => l.Id == music.Id).ExecuteUpdateAsync(s => s
                .SetProperty(l => l.AlbumsWithoutName, choice).SetProperty(l => l.AlbumNamesPending, true));
            Assert.True(await WorkerScan(music));
            Assert.Equal([choice, choice], await Grouped());
        }
    }

    [Theory]
    [InlineData("finished")]    // its first scan ended
    [InlineData("stopped")]     // its first scan was stopped, and saved a track
    [InlineData("overlap")]     // it never saved a file, and the folders inside lie inside each other
    public async Task OldFoldersInsideEachOther_StayAsTheyAre(string outer)
    {
        var db = TestDatabase.Context;
        var root = NewFolder();
        await Song(Path.Combine(root, "House", "Deep"), "Old Album", "Old Artist", "One");
        var house = await Added(Path.Combine(root, "House"));
        var music = await Stored(root);
        if (outer == "finished")
            await db.MusicLibraries.Where(l => l.Id == music.Id).ExecuteUpdateAsync(s => s.SetProperty(l => l.LastScan, DateTime.UtcNow));
        else if (outer == "overlap")
            await Stored(Path.Combine(root, "House", "Deep"));
        else
        {
            var file = await Song(Path.Combine(root, "Other"), "Other Album", "Other Artist", "Two");
            await Added(Path.Combine(root, "Other"));
            await db.AudioFiles.Where(f => f.FilePath == file).ExecuteUpdateAsync(s => s.SetProperty(f => f.LibraryId, music.Id));
        }

        Assert.False(await CreateServices().IndexerService.TakeInFoldersInside((await db.MusicLibraries.FindAsync(music.Id))!));

        Assert.NotNull(await Row(house));
        Assert.Equal(1, await FilesIn(house));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Combine_WaitsForADriveThatIsAway(bool removedMeanwhile)
    {
        var user = TestDatabase.SignIn($"combine-away-{removedMeanwhile}");
        var root = NewFolder();
        var folder = Path.Combine(root, "House");
        var song = await Song(folder, "Away Album", "Away Artist", "One");
        var house = await Added(folder);
        var added = await Song(Path.Combine(root, "New"), "Away New", "Away Artist", "Two");
        var track = await TrackAt(song);
        await ListOf(user, PlaylistType.Normal, track.Id);
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = user, TrackId = track.Id, PlayedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        var before = await Belongings(folder);
        var music = await Stored(root);
        var drive = Path.Combine(NewFolder(), "House");

        Directory.Move(folder, drive);
        Assert.False(await WorkerScan(music));
        Directory.CreateDirectory(folder);   // its mount folder
        Assert.False(await WorkerScan(music));
        Assert.Equal(before, await Belongings(folder));
        Assert.Equal(default, (await Row(music))!.LastScan);
        Assert.NotNull(await Row(house));

        if (removedMeanwhile)
        {
            await Removed(house);
            Assert.True(await WorkerScan(music));
            Assert.Equal("Two", (await TrackAt(added)).Title);
        }
        Directory.Delete(folder);
        Directory.Move(drive, folder);
        Assert.True(await WorkerScan(music));
        Assert.Equal((track.Id, track.CreatedAt, track.AlbumId), await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == song)
            .Select(t => ValueTuple.Create(t.Id, t.CreatedAt, t.AlbumId)).SingleAsync());
        Assert.Equal(track.Id, (await TestDatabase.Context.TrackPlays.SingleAsync(p => p.UserId == user)).TrackId);
        if (!removedMeanwhile) Assert.Equal(before, await Belongings(folder));
        Assert.Equal(2, await FilesIn(music));
        Assert.Null(await Row(house));
    }
}
