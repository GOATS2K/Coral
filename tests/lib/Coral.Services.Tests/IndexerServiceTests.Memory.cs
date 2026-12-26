using System.Security.Cryptography;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>What belongs to tracks that leave with their music folder or drive, and comes back with the files (TrackMemory).</summary>
public partial class IndexerServiceTests
{
    private string NewFolder() => Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;

    private async Task<string> Song(string folder, string album, string artist, string title, int index = 0)
    {
        Directory.CreateDirectory(folder);
        var file = CopyTestFile(folder, index, $"{title}.flac");
        await Tag(file, album, artist, artist, title);
        return file;
    }

    private async Task<MusicLibrary> Added(string folder)
    {
        var library = new MusicLibrary { LibraryPath = folder };
        await ScanLibrary(CreateServices(), library);
        return library;
    }

    private async Task Removed(MusicLibrary library)
    {
        await CreateServices().IndexerService.RemoveLibrary(library);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task Rescan(MusicLibrary library)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private Task<Track> TrackAt(string path) => TestDatabase.Context.Tracks.AsNoTracking().Include(t => t.Album)
        .Include(t => t.Artists).ThenInclude(a => a.Artist).SingleAsync(t => t.AudioFile.FilePath == path);

    private async Task<Playlist> ListOf(Guid userId, PlaylistType type, params Guid[] tracks)
    {
        var list = new Playlist
        {
            Id = Guid.NewGuid(), Name = "Late night", Description = "", Type = type, UserId = userId,
            Tracks = tracks.Select((id, i) => new PlaylistTrack { Id = Guid.NewGuid(), TrackId = id, Position = i }).ToList(),
        };
        TestDatabase.Context.Playlists.Add(list);
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        return list;
    }

    private static string FilesOf(string folder) => string.Join("\n", Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Order()
        .Select(f => $"{f} {File.GetLastWriteTimeUtc(f):O} {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f)))}"));

    [Fact]
    public async Task RemovedFolder_AddedAgain_GivesEverythingBack_ForEachUser()
    {
        var db = TestDatabase.Context;
        var other = TestDatabase.SignIn("other");
        var owner = TestDatabase.SignIn("memory-owner");
        var folder = NewFolder();
        var one = await Song(Path.Combine(folder, "a"), "Memory Album", "Memory Artist", "One");
        var two = await Song(Path.Combine(folder, "a"), "Memory Album", "Memory Artist", "Two");
        var seedFile = await Song(NewFolder(), "Elsewhere", "Another Artist", "Seed");
        var elsewhere = await Added(Path.GetDirectoryName(seedFile)!);
        var library = await Added(folder);
        var (first, second, seed) = (await TrackAt(one), await TrackAt(two), await TrackAt(seedFile));
        var artist = first.Artists.Single().Artist;
        await db.Tracks.Where(t => t.Id == first.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.MusicalKey, "8A")
            .SetProperty(t => t.MusicalKeySource, MusicalKeySource.Estimated).SetProperty(t => t.MoodHappy, 0.5f).SetProperty(t => t.Valence, 6f));
        var list = await ListOf(owner, PlaylistType.Normal, second.Id, seed.Id, first.Id, second.Id);
        var liked = await ListOf(other, PlaylistType.LikedSongs, first.Id);
        var at = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.TrackPlays.AddRange(
            new TrackPlay { UserId = owner, TrackId = first.Id, PlayedAt = at, ListenedSeconds = 7, PlaylistId = list.Id, SeedTrackId = seed.Id },
            new TrackPlay { UserId = other, TrackId = first.Id, PlayedAt = at.AddDays(1), SeedTrackId = second.Id });
        db.ExcludedTracks.Add(new ExcludedTrack { UserId = other, TrackId = second.Id });
        db.FavoriteAlbums.Add(new FavoriteAlbum { UserId = other, AlbumId = first.AlbumId });
        db.FavoriteArtists.Add(new FavoriteArtist { UserId = owner, ArtistId = artist.Id });
        db.TagOverrides.Add(new TagOverride { TrackId = second.Id, Key = TagKeys.Title, Value = "Two in Coral", FileValue = "Two" });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var files = FilesOf(folder);

        await Removed(library);

        Assert.False(await db.Tracks.AnyAsync(t => t.Id == first.Id || t.Id == second.Id));
        Assert.False(await db.Albums.AnyAsync(a => a.Id == first.AlbumId));
        Assert.False(await db.Artists.AnyAsync(a => a.Id == artist.Id));
        Assert.False(await db.MusicLibraries.AnyAsync(l => l.Id == library.Id));
        Assert.False(await db.TrackPlays.AnyAsync(p => p.UserId == owner || p.UserId == other));
        var gone = await GoneTracks.Of(db, list.Id);
        Assert.Equal([0, 2, 3], gone.Select(g => g.Position));
        Assert.Equal(("One", "Memory Artist", first.DurationInSeconds, false), (gone[1].Title, gone[1].Artist, gone[1].DurationInSeconds, gone[1].FileGone));
        Assert.Single(await GoneTracks.Of(db, liked.Id));

        await Added(folder);
        db.ChangeTracker.Clear();

        Assert.Equal(files, FilesOf(folder));
        var (firstNow, secondNow) = (await TrackAt(one), await TrackAt(two));
        Assert.Equal((first.Id, first.CreatedAt, first.AlbumId, first.Album.CreatedAt), (firstNow.Id, firstNow.CreatedAt, firstNow.AlbumId, firstNow.Album.CreatedAt));
        Assert.Equal((second.Id, "Two in Coral"), (secondNow.Id, secondNow.Title));
        Assert.Equal(("8A", MusicalKeySource.Estimated, 0.5f, 6f), (firstNow.MusicalKey, firstNow.MusicalKeySource, firstNow.MoodHappy, firstNow.Valence));
        Assert.Equal(artist.Id, firstNow.Artists.Single().ArtistId);
        Assert.Empty(await GoneTracks.Of(db, list.Id));
        Assert.Equal([second.Id, seed.Id, first.Id, second.Id], await db.PlaylistTracks.Where(p => p.PlaylistId == list.Id).OrderBy(p => p.Position).Select(p => p.Track.Id).ToListAsync());
        var mine = await db.TrackPlays.SingleAsync(p => p.UserId == owner);
        Assert.Equal((first.Id, at, 7, list.Id, seed.Id), (mine.TrackId, mine.PlayedAt, mine.ListenedSeconds, mine.PlaylistId, mine.SeedTrackId));
        Assert.Equal(first.Id, (await db.TrackPlays.SingleAsync(p => p.UserId == other)).TrackId);
        Assert.Equal(second.Id, (await db.ExcludedTracks.IgnoreQueryFilters().SingleAsync(e => e.UserId == other)).TrackId);
        Assert.Equal(first.AlbumId, (await db.FavoriteAlbums.IgnoreQueryFilters().SingleAsync(f => f.UserId == other)).AlbumId);
        Assert.Equal(artist.Id, (await db.FavoriteArtists.IgnoreQueryFilters().SingleAsync(f => f.UserId == owner)).ArtistId);
        Assert.False(await db.RememberedTracks.AnyAsync() || await db.RememberedAlbums.AnyAsync() || await db.RememberedArtists.AnyAsync() || await db.RememberedTagOverrides.AnyAsync());
        Assert.True(await db.MusicLibraries.AnyAsync(l => l.Id == elsewhere.Id));
    }

    [Fact]
    public async Task RemovedFolder_AddedAgain_KeepsWhatLastFmHas()
    {
        var db = TestDatabase.Context;
        var user = TestDatabase.SignIn("scrobbler");
        var folder = NewFolder();
        var file = await Song(folder, "Sent Album", "Sent Artist", "Sent");
        var library = await Added(folder);
        var track = await TrackAt(file);
        var now = DateTime.UtcNow;
        ScrobbleState?[] states = [ScrobbleState.Done, ScrobbleState.Sending, null];
        db.TrackPlays.AddRange(states.Select((state, i) => new TrackPlay
            { UserId = user, TrackId = track.Id, PlayedAt = now.AddHours(-1 - i), ListenedSeconds = 200, Scrobble = state }));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        await Removed(library);
        await Added(folder);
        // The test file is too short for Last.fm.
        await db.Tracks.Where(t => t.Id == track.Id).ExecuteUpdateAsync(s => s.SetProperty(t => t.DurationInSeconds, 200));
        db.ChangeTracker.Clear();

        Assert.Equal(states, await db.TrackPlays.Where(p => p.UserId == user).OrderByDescending(p => p.PlayedAt).Select(p => p.Scrobble).ToListAsync());
        var accounts = new Coral.Services.LastFm.LastFmAccounts(db, new(new("key", "secret")), TimeProvider.System);
        // Only the play that was never sent waits for Last.fm.
        Assert.Equal(now.AddHours(-3), (await accounts.Waiting(user, DateTime.MinValue).SingleAsync()).PlayedAt);
    }

    [Fact]
    public async Task TwoFoldersRemoved_ComeBackThroughTheirParent_InTheSamePlaces()
    {
        var owner = TestDatabase.SignIn("parent-owner");
        var music = NewFolder();
        List<string> files = [];
        // More folders than a scan saves at once, and another order in the playlist
        for (var i = 0; i < 56; i++) files.Add(await Song(Path.Combine(music, i % 2 == 0 ? "House" : "Techno", $"{i:D2}"), $"P{i}", "Parent Artist", $"P{i}"));
        var house = await Added(Path.Combine(music, "House"));
        var techno = await Added(Path.Combine(music, "Techno"));
        var ids = new List<Guid>();
        foreach (var file in files) ids.Add((await TrackAt(file)).Id);
        ids.Reverse();
        var list = await ListOf(owner, PlaylistType.Normal, [.. ids]);
        TestDatabase.Context.TrackPlays.AddRange(ids.Select(id => new TrackPlay { UserId = owner, TrackId = id, PlayedAt = DateTime.UtcNow }));
        await TestDatabase.Context.SaveChangesAsync();

        await Removed(house);
        await Removed(techno);
        Assert.Equal(56, (await GoneTracks.Of(TestDatabase.Context, list.Id)).Count);

        // The first scan stops after its first save, and the folder is removed again
        var library = new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = music, AudioFiles = [] };
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        var services = CreateServices();
        await foreach (var e in services.IndexerService.IndexDirectoryGroups(services.DirectoryScanner.ScanLibrary(library, false), library, CancellationToken.None))
            if (e.Operation == IndexerOperation.BatchSaved) break;
        // Every scan of the server has its own context
        TestDatabase.Context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite(TestDatabase.Context.Database.GetDbConnection()).Options) { CurrentUserId = owner };
        Assert.InRange(await TestDatabase.Context.Tracks.CountAsync(t => ids.Contains(t.Id)), 50, 55);
        await Removed(library);

        await Added(music);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(ids, await TestDatabase.Context.PlaylistTracks.Where(p => p.PlaylistId == list.Id).OrderBy(p => p.Position).Select(p => p.Track.Id).ToListAsync());
        Assert.Equal(56, await TestDatabase.Context.TrackPlays.Where(p => p.UserId == owner).Select(p => p.TrackId).Distinct().CountAsync());
        Assert.Equal(56, await TestDatabase.Context.TrackPlays.CountAsync(p => p.UserId == owner));
    }

    [Fact]
    public async Task UnpluggedDriveInAFolder_KeepsPlaysAndPlaces_AndASingleFileSaysSo()
    {
        var owner = TestDatabase.SignIn("drive-owner");
        var folder = NewFolder();
        var stays = await Song(Path.Combine(folder, "disk"), "Disk", "Disk Artist", "Stays");
        var alone = await Song(Path.Combine(folder, "disk"), "Disk", "Disk Artist", "Alone");
        var onDrive = await Song(Path.Combine(folder, "usb"), "Usb", "Usb Artist", "Drive");
        var library = await Added(folder);
        var (driveId, aloneId) = ((await TrackAt(onDrive)).Id, (await TrackAt(alone)).Id);
        var list = await ListOf(owner, PlaylistType.Normal, driveId, (await TrackAt(stays)).Id, aloneId);
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = owner, TrackId = driveId, PlayedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();
        var away = NewFolder();

        Directory.Move(Path.Combine(folder, "usb"), Path.Combine(away, "usb"));
        Directory.CreateDirectory(Path.Combine(folder, "usb"));
        File.Move(alone, Path.Combine(away, "Alone.flac"));
        await Rescan(library);
        Assert.Equal([(0, false), (2, true)], (await GoneTracks.Of(TestDatabase.Context, list.Id)).Select(g => (g.Position, g.FileGone)));

        Directory.Delete(Path.Combine(folder, "usb"));
        Directory.Move(Path.Combine(away, "usb"), Path.Combine(folder, "usb"));
        File.Move(Path.Combine(away, "Alone.flac"), alone);
        await Rescan(library);
        Assert.Equal((driveId, aloneId), ((await TrackAt(onDrive)).Id, (await TrackAt(alone)).Id));
        Assert.Empty(await GoneTracks.Of(TestDatabase.Context, list.Id));
        Assert.Equal(driveId, (await TestDatabase.Context.TrackPlays.SingleAsync(p => p.UserId == owner)).TrackId);
    }

    [Fact]
    public async Task AnotherFileAtThePath_GetsNothing_AndTheFirstOneGetsItsOwnBack()
    {
        var owner = TestDatabase.SignIn("path-owner");
        var folder = NewFolder();
        await Song(folder, "Kept", "Path Artist", "Kept");
        var file = await Song(folder, "Path", "Path Artist", "First");
        var library = await Added(folder);
        var id = (await TrackAt(file)).Id;
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = owner, TrackId = id, PlayedAt = DateTime.UtcNow });
        TestDatabase.Context.TagOverrides.Add(new TagOverride { TrackId = id, Key = TagKeys.Album, Value = "In Coral", FileValue = TagEditService.UnknownFileValue, WritePending = true });
        await TestDatabase.Context.SaveChangesAsync();
        var first = Path.Combine(NewFolder(), "First.flac");
        File.Move(file, first);
        await Rescan(library);

        var second = await Song(NewFolder(), "Other", "Other Artist", "A much longer title than the first one had", 1);
        File.Move(second, file);
        await Rescan(library);
        var other = await TrackAt(file);
        Assert.NotEqual(id, other.Id);
        Assert.Equal("Other", other.Album.Name);
        Assert.False(await TestDatabase.Context.TrackPlays.AnyAsync(p => p.UserId == owner));
        Assert.False(await TestDatabase.Context.TagOverrides.AnyAsync(o => o.TrackId == other.Id));

        File.Delete(file);
        await Rescan(library);
        // Another app added a picture meanwhile: the same file, but not byte for byte
        await Tag(first, "Path", "Path Artist", "Path Artist", "First", SolidPng(SkiaSharp.SKColors.Red));
        File.Move(first, file);
        await Rescan(library);
        var back = await TrackAt(file);
        Assert.Equal((id, "In Coral"), (back.Id, back.Album.Name));
        Assert.True(await TestDatabase.Context.TrackPlays.AnyAsync(p => p.TrackId == id));
        // It never goes into a file that isn't the very same
        Assert.False((await TestDatabase.Context.TagOverrides.SingleAsync(o => o.TrackId == id)).WritePending);
    }

    [Fact]
    public async Task StopBeforeRecall_TheNextScanGivesItBackOnce()
    {
        var owner = TestDatabase.SignIn("stop-owner");
        var folder = NewFolder();
        var file = await Song(folder, "Stop", "Stop Artist", "Stop");
        var library = await Added(folder);
        var track = await TrackAt(file);
        var remembered = new RememberedTrack
        {
            Id = track.Id, FilePath = file, Title = "Stop", Artist = "Stop Artist", Analysis = "{}", HiddenBy = "[]",
            Plays = $$"""[{"Id":"{{Guid.NewGuid()}}","UserId":"{{owner}}","PlayedAt":"2026-05-01T12:00:00Z","CreatedAt":"2026-05-01T12:00:00Z"}]""",
        };
        TestDatabase.Context.RememberedTracks.Add(remembered);
        await TestDatabase.Context.SaveChangesAsync();
        await Rescan(library);
        await Rescan(library);
        Assert.Equal(track.Id, (await TestDatabase.Context.TrackPlays.SingleAsync(p => p.UserId == owner)).TrackId);
    }

    [Fact]
    public async Task StopBeforeRecall_TheNextScanReadsTheFileAgain_WithTheTagsSavedInCoral()
    {
        var folder = NewFolder();
        var file = await Song(folder, "File Album", "File Artist", "File Title");
        var library = await Added(folder);
        var id = (await TrackAt(file)).Id;
        TestDatabase.Context.TagOverrides.AddRange(
            new TagOverride { TrackId = id, Key = TagKeys.Title, Value = "Coral Title", FileValue = "File Title" },
            new TagOverride { TrackId = id, Key = TagKeys.Artist, Value = "Coral Artist", FileValue = "File Artist" },
            new TagOverride { TrackId = id, Key = TagKeys.Album, Value = "Coral Album", FileValue = "File Album" });
        await TestDatabase.Context.SaveChangesAsync();
        await Removed(library);
        var remembered = await TestDatabase.Context.RememberedTracks.AsNoTracking().SingleAsync(t => t.Id == id);
        var tags = await TestDatabase.Context.RememberedTagOverrides.AsNoTracking().Where(o => o.TrackId == id).ToListAsync();
        library = await Added(folder);
        // As a stop leaves it after the tracks are saved: the tags are only in the memory, and the file counts as not read
        await TestDatabase.Context.TagOverrides.Where(o => o.TrackId == id).ExecuteDeleteAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        TestDatabase.Context.RememberedTracks.Add(remembered);
        TestDatabase.Context.RememberedTagOverrides.AddRange(tags);
        await TestDatabase.Context.SaveChangesAsync();
        await TestDatabase.Context.AudioFiles.ExecuteUpdateAsync(set => set.SetProperty(f => f.UpdatedAt, DateTime.MinValue));

        await Rescan(library);

        var track = await TrackAt(file);
        Assert.Equal((id, "Coral Title", "Coral Artist", "Coral Album"), (track.Id, track.Title, track.Artists.Single().Artist.Name, track.Album.Name));
        Assert.Equal(3, await TestDatabase.Context.TagOverrides.CountAsync(o => o.TrackId == id));
        Assert.False(await TestDatabase.Context.RememberedTagOverrides.AnyAsync());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]    // their file alone is gone
    public async Task AnArtistOfASharedAlbum_ComesBackAFavourite(bool folderRemoved)
    {
        var db = TestDatabase.Context;
        var users = new[] { TestDatabase.SignIn("artist-one"), TestDatabase.SignIn("artist-two") };
        async Task<string> OnCompilation(string folder, string artist)
        {
            var file = CopyTestFile(folder, 0, $"{artist}.flac");
            await Tag(file, "Shared Compilation", artist, "Various Artists", artist);
            return file;
        }
        var here = NewFolder();
        var file = await OnCompilation(here, "Leaving Artist");
        if (!folderRemoved) await Song(here, "Other", "Other Artist", "Other");
        var stays = await OnCompilation(NewFolder(), "Staying Artist");
        var library = await Added(here);
        await Added(Path.GetDirectoryName(stays)!);
        var track = await TrackAt(file);
        Assert.Equal((await TrackAt(stays)).AlbumId, track.AlbumId);
        var artist = track.Artists.Single().Artist;
        var staying = (await TrackAt(stays)).Artists.Single().ArtistId;
        var at = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        db.FavoriteArtists.AddRange(users.Select(u => new FavoriteArtist { UserId = u, ArtistId = artist.Id, CreatedAt = at }));
        db.FavoriteArtists.Add(new FavoriteArtist { UserId = users[0], ArtistId = staying });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var away = Path.Combine(NewFolder(), "away.flac");
        if (folderRemoved) await Removed(library);
        else
        {
            File.Move(file, away);
            await Rescan(library);
        }
        Assert.False(await db.Artists.AnyAsync(a => a.Id == artist.Id));
        // Nothing is remembered of artists that are still here: a favourite taken off meanwhile stays off
        Assert.Equal([artist.Id], await db.RememberedArtists.Where(a => a.FavoritedBy != "[]").Select(a => a.Id).ToListAsync());

        if (folderRemoved) await Added(here);
        else
        {
            File.Move(away, file);
            await Rescan(library);
        }
        db.ChangeTracker.Clear();
        var back = (await TrackAt(file)).Artists.Single().Artist;
        Assert.Equal((artist.Id, artist.CreatedAt), (back.Id, back.CreatedAt));
        var favourites = await db.FavoriteArtists.IgnoreQueryFilters().Where(f => f.ArtistId == artist.Id).ToListAsync();
        Assert.Equal(users.Order(), favourites.Select(f => f.UserId).Order());
        Assert.All(favourites, f => Assert.Equal(at, f.CreatedAt));
        Assert.False(await db.RememberedArtists.AnyAsync());
    }

    [Fact]
    public async Task RemovedFolder_AnAlbumWithTracksElsewhereStays()
    {
        var (here, there) = (NewFolder(), NewFolder());
        var one = await Song(here, "Shared", "Shared Artist", "One");
        var two = await Song(there, "Shared", "Shared Artist", "Two");
        var library = await Added(here);
        await Added(there);
        var album = (await TrackAt(two)).AlbumId;
        Assert.Equal(album, (await TrackAt(one)).AlbumId);
        Assert.Equal(new FolderRemoval(1, 0), await CreateLibraryService().CountRemoval(library.Id));
        await Removed(library);
        Assert.Equal(album, (await TrackAt(two)).AlbumId);
        await Added(here);
        Assert.Equal(album, (await TrackAt(one)).AlbumId);
    }
}
