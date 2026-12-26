using Coral.Database.Models;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Albums of one release that their tags split, joined after the scan (AlbumJoins). Invented names.</summary>
public partial class IndexerServiceTests
{
    private static async Task TagRelease(string file, string album, string artist, string albumArtist, int? track,
        int? year = null, string? title = null)
    {
        var t = new ATL.Track(file)
        {
            Album = album, Artist = artist, AlbumArtist = albumArtist, Title = title ?? $"{artist} {track}",
            TrackNumber = track ?? 0, TrackTotal = 0, DiscTotal = 0, DiscNumber = 0, Year = year ?? 0,
        };
        t.EmbeddedPictures.Clear();
        await t.SaveAsync();
    }

    private string NewLibraryFolder() =>
        Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString())).FullName;

    private static MusicLibrary LibraryAt(string folder) => new() { LibraryPath = folder, AudioFiles = new List<AudioFile>() };

    /// <summary>iTunes without the compilation flag: Music/artist/Hits Mix/NN.flac, no album artist tag.</summary>
    private async Task<string> ItunesPiece(string library, string artist, int track, int? year = 2005)
    {
        var file = CopyTestFile(Path.Combine(library, "Music", artist, "Hits Mix"), track, $"{track:00} Song.flac");
        await TagRelease(file, "Hits Mix", artist, "", track, year);
        return file;
    }

    /// <summary>The library's albums as sets of file paths below its folder, with name and year, in a stable order.</summary>
    private async Task<List<string>> AlbumsOf(string library)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var prefix = library.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        var rows = await TestDatabase.Context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.FilePath.StartsWith(prefix))
            .Select(t => new { t.AudioFile.FilePath, t.AlbumId, t.Album.Name, t.Album.ReleaseYear })
            .ToListAsync();
        return rows.GroupBy(r => r.AlbumId)
            .Select(g => $"{g.First().Name} ({g.First().ReleaseYear}): " + string.Join(", ",
                g.Select(r => Path.GetRelativePath(library, r.FilePath)).Order(StringComparer.Ordinal)))
            .Order(StringComparer.Ordinal)
            .ToList();
    }

    [Fact]
    public async Task ScanLibrary_ItunesArtistFolders_AreOneVariousArtistsAlbum_FoundByEveryArtist()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var ana = await ItunesPiece(library, "Ana", 1);
        var bo = await ItunesPiece(library, "Bo", 2, year: null);
        var cy = await ItunesPiece(library, "Cy", 3);

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumIdOf(ana);
        Assert.Equal(album, await AlbumIdOf(bo));
        Assert.Equal(album, await AlbumIdOf(cy));
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), (await AlbumCreditsOf(ana))[0]);
        var row = await TestDatabase.Context.Albums.SingleAsync(a => a.Id == album);
        Assert.Equal(2005, row.ReleaseYear);
        Assert.Equal(AlbumType.Compilation, row.Type);
        foreach (var word in new[] { "various artists", "ana", "bo", "cy" })
            Assert.Contains(word, row.SearchText);
        var search = new SearchService(TestDatabase.Context, NSubstitute.Substitute.For<Coral.Services.Helpers.IFavoritedMappingHelper>());
        foreach (var query in new[] { "hits mix various artists", "hits mix cy" })
        {
            var found = await search.Search(query, type: Coral.Services.Models.SearchType.Albums);
            Assert.Contains(album, found.Data.Albums.Select(a => a.Id));
        }
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_ALooseFileWithoutTotals_JoinsItsAlbum_AndLeavesWhenItsTagsChange()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var album = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            var file = CopyTestFile(Path.Combine(library, "Lumen - Night Drive (2019)"), i, $"{i:00}.flac");
            await TagRelease(file, "Night Drive", "Lumen", "Lumen", i, 2019);
            var track = new ATL.Track(file) { TrackTotal = 3, DiscTotal = 1 };
            await track.SaveAsync();
            album.Add(file);
        }
        var other = CopyTestFile(Path.Combine(library, "Downloads"), 1, "other.flac");
        await TagRelease(other, "Alpha", "Ana", "Ana", 1, 2011);
        var libraryRow = LibraryAt(library);
        await ScanLibrary(services, libraryRow);
        var id = await AlbumIdOf(album[0]);

        var loose = CopyTestFile(Path.Combine(library, "Downloads"), 3, "03 - Lumen.flac");
        await TagRelease(loose, "Night Drive", "Lumen", "Lumen", 3, 2019);
        await ScanLibrary(services, libraryRow);

        // The album keeps its id, so favourites and downloads of it stay
        Assert.Equal(id, await AlbumIdOf(loose));
        Assert.Equal(id, await AlbumIdOf(album[0]));
        Assert.NotEqual(id, await AlbumIdOf(other));
        Assert.Equal(2, (await AlbumsOf(library)).Count);

        await TagRelease(loose, "Night Drive", "Lumen", "Lumen", 3, 2020);
        File.SetLastWriteTimeUtc(loose, DateTime.UtcNow.AddMinutes(1));
        await ScanLibrary(services, libraryRow);

        // Split again: the album has a new id, and its old one opens it
        var after = await AlbumIdOf(album[0]);
        Assert.Equal(after, await AlbumIdOf(album[2]));
        Assert.NotEqual(after, await AlbumIdOf(loose));
        Assert.Equal(after, (await TestDatabase.Context.AlbumRedirects.AsNoTracking().SingleAsync(r => r.FromAlbumId == id)).ToAlbumId);
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_OneFolder_AnAlbumArtistPerTrack_IsOneVariousArtistsAlbum()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "VA - Summer Hits (2004)");
        var files = new List<string>();
        foreach (var (artist, i) in new[] { "Ana", "Bo", "Cy" }.Select((a, i) => (a, i + 1)))
        {
            var file = CopyTestFile(folder, i, $"{i:00}.flac");
            await TagRelease(file, "Summer Hits", artist, artist, i, year: i == 3 ? 1999 : 2004);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));

        Assert.Single(await AlbumsOf(library));
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), (await AlbumCreditsOf(files[0]))[0]);
        Assert.Equal(2004, (await TestDatabase.Context.Albums.SingleAsync(a => a.Id == AlbumIdOfSync(files[0]))).ReleaseYear);
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_IpodFolders_OneAlbumArtist_AreOneAlbum()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var music = Path.Combine(library, "iPod_Control", "Music");
        var files = new List<string>();
        foreach (var (folder, i) in new[] { "F02", "F17", "F40" }.Select((f, i) => (f, i + 1)))
        {
            var file = CopyTestFile(Path.Combine(music, folder), i, $"QWER{i}.flac");
            await TagRelease(file, "Road Songs", "Ana", "Ana", i, year: i == 2 ? null : 2010);
            files.Add(file);
        }
        // Another album in one of the folders stays its own
        var other = CopyTestFile(Path.Combine(music, "F17"), 0, "ZXCV.flac");
        await TagRelease(other, "Other Songs", "Bo", "Bo", 1, 2011);

        await ScanLibrary(services, LibraryAt(library));

        Assert.Equal(2, (await AlbumsOf(library)).Count);
        Assert.Equal(await AlbumIdOf(files[0]), await AlbumIdOf(files[1]));
        Assert.Equal(await AlbumIdOf(files[0]), await AlbumIdOf(files[2]));
        Assert.Equal([new AlbumCredit("Ana", ArtistRole.Main)], await AlbumCreditsOf(files[0]));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_JoinInTwoScans_EqualsOneScan_AndKeepsTheAlbum()
    {
        var services = CreateServices();
        var twoScans = NewLibraryFolder();
        await ItunesPiece(twoScans, "Ana", 1);
        await ItunesPiece(twoScans, "Bo", 2, year: null);
        var library = LibraryAt(twoScans);
        await ScanLibrary(services, library);
        var joined = Assert.Single(await AlbumsOf(twoScans));
        var albumId = await TestDatabase.Context.Albums.Where(a => a.Name == "Hits Mix").Select(a => a.Id).SingleAsync();

        await ItunesPiece(twoScans, "Cy", 3);
        await ScanLibrary(services, library);

        var oneScan = NewLibraryFolder();
        foreach (var (artist, i) in new[] { "Ana", "Bo", "Cy" }.Select((a, i) => (a, i + 1)))
            await ItunesPiece(oneScan, artist, i, year: artist == "Bo" ? null : 2005);
        await ScanLibrary(services, LibraryAt(oneScan));

        Assert.Equal(await AlbumsOf(oneScan), await AlbumsOf(twoScans));
        Assert.Single(await AlbumsOf(twoScans));
        Assert.Contains(albumId, await TestDatabase.Context.Albums.Select(a => a.Id).ToListAsync());
        Assert.NotEqual(joined, (await AlbumsOf(twoScans))[0]);
        await AssertNoOrphans();
    }

    [Theory]
    [InlineData("duplicate number")]
    [InlineData("second year")]
    public async Task ScanLibrary_JoinThatNoLongerHolds_SplitsAsOneScanWould(string conflict)
    {
        var services = CreateServices();
        var twoScans = NewLibraryFolder();
        var ana = await ItunesPiece(twoScans, "Ana", 1);
        await ItunesPiece(twoScans, "Bo", 2);
        var library = LibraryAt(twoScans);
        await ScanLibrary(services, library);
        Assert.Single(await AlbumsOf(twoScans));
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = await AlbumIdOf(ana), UserId = me, CreatedAt = DateTime.UtcNow });
        await TestDatabase.Context.SaveChangesAsync();

        async Task AddCy(string folder) =>
            await ItunesPiece(folder, "Cy", conflict == "duplicate number" ? 2 : 3, year: conflict == "second year" ? 2006 : 2005);
        await AddCy(twoScans);
        await ScanLibrary(services, library);

        var oneScan = NewLibraryFolder();
        await ItunesPiece(oneScan, "Ana", 1);
        await ItunesPiece(oneScan, "Bo", 2);
        await AddCy(oneScan);
        await ScanLibrary(services, LibraryAt(oneScan));

        Assert.Equal(3, (await AlbumsOf(oneScan)).Count);
        Assert.Equal(await AlbumsOf(oneScan), await AlbumsOf(twoScans));
        // The favourite stays on a piece of the album that was split
        TestDatabase.Context.ChangeTracker.Clear();
        var favourite = await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).SingleAsync();
        Assert.True(await TestDatabase.Context.Tracks.AnyAsync(t => t.AlbumId == favourite));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_IpodFolders_NoAlbumArtistTag_AreOneAlbumByTheArtist()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var music = Path.Combine(library, "iPod_Control", "Music");
        var files = new List<string>();
        foreach (var (folder, i) in new[] { "F05", "F11", "F29" }.Select((f, i) => (f, i + 1)))
        {
            var file = CopyTestFile(Path.Combine(music, folder), i, $"ASDF{i}.flac");
            await TagRelease(file, "Field Notes", "Gus", "", i, year: i == 3 ? null : 2012);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));

        Assert.Single(await AlbumsOf(library));
        Assert.Equal([new AlbumCredit("Gus", ArtistRole.Main)], await AlbumCreditsOf(files[0]));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_IpodJoinThatGetsASecondYear_SplitsAsOneScanWould()
    {
        var services = CreateServices();
        async Task<string> Piece(string library, string folder, int track, int? year)
        {
            var file = CopyTestFile(Path.Combine(library, "iPod_Control", "Music", folder), track, $"QWER{track}.flac");
            await TagRelease(file, "Road Songs", "Ana", "Ana", track, year);
            return file;
        }
        var twoScans = NewLibraryFolder();
        await Piece(twoScans, "F02", 1, 2010);
        await Piece(twoScans, "F17", 2, null);
        var library = LibraryAt(twoScans);
        await ScanLibrary(services, library);
        Assert.Single(await AlbumsOf(twoScans));

        await Piece(twoScans, "F33", 3, 2011);
        await ScanLibrary(services, library);

        var oneScan = NewLibraryFolder();
        await Piece(oneScan, "F02", 1, 2010);
        await Piece(oneScan, "F17", 2, null);
        await Piece(oneScan, "F33", 3, 2011);
        await ScanLibrary(services, LibraryAt(oneScan));

        Assert.Equal(3, (await AlbumsOf(oneScan)).Count);
        Assert.Equal(await AlbumsOf(oneScan), await AlbumsOf(twoScans));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_Join_KeepsPlaysPlaylistsFavourites_AndTheOldestAddedDate()
    {
        var services = CreateServices();
        var folder = NewLibraryFolder();
        var ana = await ItunesPiece(folder, "Ana", 1);
        var library = LibraryAt(folder);
        await ScanLibrary(services, library);
        var piece = await AlbumIdOf(ana);
        var added = new DateTime(2020, 5, 1, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == piece).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added));
        var track = await TestDatabase.Context.Tracks.SingleAsync(t => t.AudioFile.FilePath == ana);
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = piece, UserId = me, CreatedAt = DateTime.UtcNow });
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = me, TrackId = track.Id, PlayedAt = DateTime.UtcNow });
        TestDatabase.Context.Playlists.Add(new Playlist
        {
            Name = "Mine", Description = "", UserId = me,
            Tracks = [new PlaylistTrack { TrackId = track.Id, Position = 0 }],
        });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        var bo = await ItunesPiece(folder, "Bo", 2);
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();

        var joined = await AlbumIdOf(ana);
        Assert.Equal(joined, await AlbumIdOf(bo));
        Assert.Equal(added, (await TestDatabase.Context.Albums.SingleAsync(a => a.Id == joined)).CreatedAt);
        Assert.Equal([joined], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.TrackPlays.Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.Set<PlaylistTrack>().Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track.Id, (await TestDatabase.Context.Tracks.SingleAsync(t => t.AudioFile.FilePath == ana)).Id);

        // A changed file and a full rescan: the same album, its favourite and date
        await TagRelease(bo, "Hits Mix", "Bo", "", 2, 2005, title: "Bo (Edit)");
        await ScanLibrary(services, library);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(joined, await AlbumIdOf(ana));
        Assert.Equal(joined, await AlbumIdOf(bo));
        Assert.Equal(added, (await TestDatabase.Context.Albums.SingleAsync(a => a.Id == joined)).CreatedAt);
        Assert.Equal([joined], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_IpodAlbumArtistSpelledTwoWays_IsOneAlbumUnderTheCommonSpelling()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var music = Path.Combine(library, "iPod_Control", "Music");
        var files = new List<string>();
        foreach (var (folder, i, albumArtist) in new[] { ("F04", 1, "Ana"), ("F19", 2, "ana"), ("F36", 3, "Ana") })
        {
            var file = CopyTestFile(Path.Combine(music, folder), i, $"TYUI{i}.flac");
            await TagRelease(file, "Road Songs", "Ana", albumArtist, i, year: i == 2 ? null : 2010);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Single(await AlbumsOf(library));
        var album = await TestDatabase.Context.Albums.SingleAsync(a => a.Id == AlbumIdOfSync(files[0]));
        Assert.Equal("Ana", album.AlbumArtistTag);
        Assert.Equal(1, await TestDatabase.Context.Albums.CountAsync(a => a.GroupKey == album.GroupKey));
        Assert.Equal([new AlbumCredit("Ana", ArtistRole.Main)], await AlbumCreditsOf(files[0]));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_DownloadsWithoutAlbumTags_StaysAsItIs()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var downloads = Path.Combine(library, "Downloads");
        var a = CopyTestFile(downloads, 0, "a.flac");
        var b = CopyTestFile(downloads, 1, "b.flac");
        await TagRelease(a, "", "Ana", "", null, year: 2001);
        await TagRelease(b, "", "Bo", "", null, year: 2002);

        await ScanLibrary(services, LibraryAt(library));

        // As the scan makes it (a folder of untagged files is one album named after it), never a joined album
        Assert.Equal(await AlbumIdOf(a), await AlbumIdOf(b));
        var album = await TestDatabase.Context.Albums.SingleAsync(x => x.Id == AlbumIdOfSync(a));
        Assert.Equal("Downloads", album.Name);
        Assert.False(album.GroupKey!.StartsWith("join:"));
        Assert.Equal([false, false], await TestDatabase.Context.Tracks.Where(t => t.AlbumId == album.Id)
            .Select(t => t.OwnAlbumTagged ?? true).ToListAsync());
        await AssertNoOrphans();
    }

    /// <summary>The album's credits and whether it reads as a compilation.</summary>
    private async Task AssertByOneArtist(string trackPath, string artist)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var credits = await AlbumCreditsOf(trackPath);
        Assert.Equal(new AlbumCredit(artist, ArtistRole.Main), credits[0]);
        Assert.DoesNotContain(credits, c => c.Name == "Various Artists");
        var album = await TestDatabase.Context.Albums.SingleAsync(a => a.Id == AlbumIdOfSync(trackPath));
        Assert.False(album.IsCompilation);
        Assert.NotEqual(AlbumType.Compilation, album.Type);
    }

    [Fact]
    public async Task ScanLibrary_IpodAlbumWithAFeaturedGuest_StaysByItsArtist()
    {
        // QA: "Road Songs" on an iPod, Eve on four tracks and "Eve Featuring Gus" on one, no album artist tag
        var services = CreateServices();
        var library = NewLibraryFolder();
        var music = Path.Combine(library, "iPod_Control", "Music");
        var files = new List<string>();
        foreach (var (folder, i) in new[] { "F00", "F07", "F21", "F33", "F49" }.Select((f, i) => (f, i + 1)))
        {
            var file = CopyTestFile(Path.Combine(music, folder), i, $"GHJK{i}.flac");
            await TagRelease(file, "Road Songs", i == 3 ? "Eve Featuring Gus" : "Eve", "", i, year: i == 5 ? null : 2009);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));

        Assert.Single(await AlbumsOf(library));
        await AssertByOneArtist(files[0], "Eve");
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_OneFolder_AlbumArtistsAAndAFeatB_IsByA()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Ana - Night Drive");
        var files = new List<string>();
        foreach (var (albumArtist, i) in new[] { "Ana", "Ana feat. Bo", "Ana", "Ana" }.Select((a, i) => (a, i + 1)))
        {
            var file = CopyTestFile(folder, i, $"{i:00}.flac");
            await TagRelease(file, "Night Drive", albumArtist, albumArtist, i, 2003);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));

        Assert.Single(await AlbumsOf(library));
        await AssertByOneArtist(files[0], "Ana");
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_OneFolder_OneTrackOfFourTaggedVariousArtists_IsByTheArtist()
    {
        var services = CreateServices();
        var library = NewLibraryFolder();
        var folder = Path.Combine(library, "Ana - Night Drive");
        var files = new List<string>();
        foreach (var (albumArtist, i) in new[] { "Ana", "Ana", "Various Artists", "Ana" }.Select((a, i) => (a, i + 1)))
        {
            var file = CopyTestFile(folder, i, $"{i:00}.flac");
            await TagRelease(file, "Night Drive", "Ana", albumArtist, i, 2003);
            files.Add(file);
        }

        await ScanLibrary(services, LibraryAt(library));

        Assert.Single(await AlbumsOf(library));
        await AssertByOneArtist(files[0], "Ana");
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_StoppedAfterItsLastBatch_TheNextScanJoins()
    {
        // 50 folders, so the scan saves them all in one batch, then stops before FinalizeIndexing (a crash, a restart)
        var services = CreateServices();
        var folder = NewLibraryFolder();
        var ana = await ItunesPiece(Path.Combine(folder, "0 iTunes"), "Ana", 1);
        var bo = await ItunesPiece(Path.Combine(folder, "0 iTunes"), "Bo", 2);
        for (var i = 0; i < 48; i++)
            await Tag(CopyTestFile(Path.Combine(folder, $"{i:00}"), i, "track.flac"), $"Album {i:00}", "Band", "Band", $"Song {i}");
        var library = new MusicLibrary { Id = Guid.NewGuid(), LibraryPath = folder, AudioFiles = new List<AudioFile>(), LastScan = DateTime.MinValue };
        TestDatabase.Context.MusicLibraries.Add(library);
        await TestDatabase.Context.SaveChangesAsync();
        await foreach (var indexed in services.IndexerService.IndexDirectoryGroups(services.DirectoryScanner.ScanLibrary(library), library))
        {
            if (indexed.Operation == IndexerOperation.BatchSaved)
                break;
        }
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.NotEqual(await AlbumIdOf(ana), await AlbumIdOf(bo));

        // A new scan reads no file, and still joins
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(await AlbumIdOf(ana), await AlbumIdOf(bo));
        Assert.False(await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id).Select(l => l.AlbumJoinsPending).SingleAsync());
        await AssertNoOrphans();
    }

    private Guid AlbumIdOfSync(string trackPath) =>
        TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == trackPath).Select(t => t.AlbumId).Single();
}
