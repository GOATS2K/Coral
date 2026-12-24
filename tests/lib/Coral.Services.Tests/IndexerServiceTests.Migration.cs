using Coral.Database.Models;
using Coral.Services.DataMigrations;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// JoinSplitAlbums: libraries a scan before AlbumJoins split are joined from the database alone, and old album ids
/// keep opening the album their tracks went to (AlbumRedirects). Invented names.
/// </summary>
public partial class IndexerServiceTests
{
    private record OldLibrary(MusicLibrary Library, string Folder, string Ana, string Bo, string Cy, List<string> Ipod,
        List<string> Summer, string Download, string HitsA, string HitsB, string Normal);

    /// <summary>
    /// The three layouts AlbumJoins joins, and what must stay: a normal album, a Downloads folder of untagged files,
    /// two "Greatest Hits" by two artists in one folder.
    /// </summary>
    private async Task<OldLibrary> ScanSplitLayouts()
    {
        var folder = NewLibraryFolder();
        var ana = await ItunesPiece(folder, "Ana", 1);
        var bo = await ItunesPiece(folder, "Bo", 2, year: null);
        var cy = await ItunesPiece(folder, "Cy", 3);

        var ipod = new List<string>();
        foreach (var (f, i) in new[] { "F03", "F17", "F41" }.Select((f, i) => (f, i + 1)))
        {
            var file = CopyTestFile(Path.Combine(folder, "iPod_Control", "Music", f), i, $"ABCD{i}.flac");
            await TagRelease(file, "Road Songs", "Eve", "Eve", i, year: i == 2 ? null : 2010);
            ipod.Add(file);
        }

        var summer = new List<string>();
        foreach (var (artist, i) in new[] { "Ana", "Bo", "Cy" }.Select((a, i) => (a, i + 1)))
        {
            var file = CopyTestFile(Path.Combine(folder, "VA - Summer Hits (2004)"), i, $"{i:00}.flac");
            await TagRelease(file, "Summer Hits", artist, artist, i, year: i == 3 ? 1999 : 2004);
            summer.Add(file);
        }

        var download = CopyTestFile(Path.Combine(folder, "Downloads"), 0, "a.flac");
        await TagRelease(download, "", "Gus", "", null, year: 2001);
        var hitsA = CopyTestFile(Path.Combine(folder, "Mixed"), 1, "a1.flac");
        await TagRelease(hitsA, "Greatest Hits", "Ana", "Ana", 1, 2000);
        var hitsB = CopyTestFile(Path.Combine(folder, "Mixed"), 2, "b1.flac");
        await TagRelease(hitsB, "Greatest Hits", "Bo", "Bo", 1, 2001);
        var normal = CopyTestFile(Path.Combine(folder, "Ivy", "Quiet Rooms"), 3, "01.flac");
        await TagRelease(normal, "Quiet Rooms", "Ivy", "Ivy", 1, 2015);

        var library = LibraryAt(folder);
        await ScanLibrary(CreateServices(), library);
        return new OldLibrary(library, folder, ana, bo, cy, ipod, summer, download, hitsA, hitsB, normal);
    }

    /// <summary>
    /// The database as a scan before AlbumJoins left it, after the TrackOwnReleaseFields migration: each track on the
    /// album of its own tags, no joined album, OwnAlbumTagged unknown.
    /// </summary>
    private async Task SplitAsAnOldScan(MusicLibrary library)
    {
        var context = TestDatabase.Context;
        context.ChangeTracker.Clear();
        var tracks = await context.Tracks.AsNoTracking()
            .Where(t => t.AudioFile.LibraryId == library.Id)
            .Select(t => new
            {
                t.Id, t.AlbumId, t.OwnAlbumName, t.OwnReleaseYear, t.OwnDiscTotal, t.OwnTrackTotal, t.OwnGroupKey,
                t.OwnAlbumArtistTag, t.OwnIsCompilation, t.Album.CreatedAt,
            })
            .ToListAsync();
        var pieces = new List<Guid>();
        foreach (var piece in tracks.GroupBy(t => new { t.OwnAlbumName, t.OwnReleaseYear, t.OwnDiscTotal, t.OwnTrackTotal, t.OwnGroupKey }))
        {
            var album = new Album
            {
                Id = Guid.NewGuid(), Name = piece.Key.OwnAlbumName!, ReleaseYear = piece.Key.OwnReleaseYear,
                DiscTotal = piece.Key.OwnDiscTotal, TrackTotal = piece.Key.OwnTrackTotal, GroupKey = piece.Key.OwnGroupKey,
                AlbumArtistTag = piece.First().OwnAlbumArtistTag, IsCompilation = piece.First().OwnIsCompilation,
                SearchText = piece.Key.OwnAlbumName!.ToLowerInvariant(), CreatedAt = piece.First().CreatedAt,
                UpdatedAt = DateTime.UtcNow,
            };
            context.Albums.Add(album);
            await context.SaveChangesAsync();
            var ids = piece.Select(t => t.Id).ToList();
            await context.Tracks.Where(t => ids.Contains(t.Id)).ExecuteUpdateAsync(s => s.SetProperty(t => t.AlbumId, album.Id));
            pieces.Add(album.Id);
        }
        await context.Tracks.Where(t => t.AudioFile.LibraryId == library.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        await context.Albums.Where(a => !a.Tracks.Any()).ExecuteDeleteAsync();
        await context.AlbumRedirects.ExecuteDeleteAsync();
        await AlbumTrackOrder.Refresh(context, CancellationToken.None, pieces);
        await AlbumCredits.Refresh(context, CancellationToken.None, pieces);
        await AlbumTypes.Refresh(context, CancellationToken.None, pieces);
        await AlbumSearchText.Refresh(context, pieces, CancellationToken.None);
        await context.ArtistsWithRoles.Where(r => !r.Tracks.Any() && !r.Albums.Any()).ExecuteDeleteAsync();
        await context.Artists.Where(a => !context.ArtistsWithRoles.Any(r => r.ArtistId == a.Id)).ExecuteDeleteAsync();
        context.ChangeTracker.Clear();
    }

    private async Task RunJoinSplitAlbums(IIndexerService? indexer = null, CancellationToken cancellationToken = default)
    {
        var services = new ServiceCollection()
            .AddSingleton(TestDatabase.Context)
            .AddSingleton(indexer ?? CreateServices().IndexerService)
            .AddSingleton(typeof(ILogger<>), typeof(NullLogger<>))
            .BuildServiceProvider();
        await new JoinSplitAlbums().Run(services, cancellationToken);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private record AlbumState(Guid Id, string Name, int? Year, DateTime CreatedAt, string? SearchText, string Credits, string Tracks);

    /// <summary>Every album of the library: its id, name, date, search text, credits and tracks.</summary>
    private async Task<List<AlbumState>> StateOf(MusicLibrary library)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var albums = await TestDatabase.Context.Albums.AsNoTracking()
            .Where(a => a.Tracks.Any(t => t.AudioFile.LibraryId == library.Id))
            .Select(a => new
            {
                a.Id, a.Name, a.ReleaseYear, a.CreatedAt, a.SearchText,
                Credits = a.ArtistLinks.OrderBy(l => l.AppearanceOrder)
                    .Select(l => l.ArtistWithRole.Artist.Name + "/" + l.ArtistWithRole.Role).ToList(),
                Tracks = a.Tracks.OrderBy(t => t.Id).Select(t => t.Id).ToList(),
            })
            .ToListAsync();
        return albums
            .Select(a => new AlbumState(a.Id, a.Name, a.ReleaseYear, a.CreatedAt, a.SearchText,
                string.Join(", ", a.Credits), string.Join(", ", a.Tracks)))
            .OrderBy(a => a.Id)
            .ToList();
    }

    [Fact]
    public async Task JoinSplitAlbums_OldLibrary_IsAsOneScan_AndAScanAfterChangesNothing()
    {
        // A real embeddings database: the migration and the scans after it keep the track's embedding
        var embeddingsFile = Path.Combine(Path.GetTempPath(), $"coral-embeddings-{Guid.NewGuid():N}.db");
        try
        {
            // Closed before the delete below: Windows can't delete an open file
            using var embeddings = new EmbeddingService(NullLogger<EmbeddingService>.Instance, embeddingsFile);
            await embeddings.InitializeAsync();
            await OldLibraryKeepsEverything(embeddings);
        }
        finally
        {
            foreach (var file in new[] { embeddingsFile, embeddingsFile + ".wal" })
                File.Delete(file);
        }
    }

    private async Task OldLibraryKeepsEverything(EmbeddingService embeddings)
    {
        var old = await ScanSplitLayouts();
        var oneScan = await AlbumsOf(old.Folder);
        Assert.Equal(7, oneScan.Count);
        await SplitAsAnOldScan(old.Library);
        Assert.Equal(12, (await AlbumsOf(old.Folder)).Count);

        // What must stay: a play, a playlist entry, a hidden track, a track and an album favourite, key and BPM, an
        // embedding, the oldest added date
        var anaPiece = await AlbumIdOf(old.Ana);
        var boPiece = await AlbumIdOf(old.Bo);
        var added = new DateTime(2019, 3, 1, 0, 0, 0, DateTimeKind.Utc);
        await TestDatabase.Context.Albums.Where(a => a.Id == boPiece).ExecuteUpdateAsync(s => s.SetProperty(a => a.CreatedAt, added));
        var track = await TestDatabase.Context.Tracks.SingleAsync(t => t.AudioFile.FilePath == old.Cy);
        track.MusicalKey = "8A";
        track.Bpm = 124;
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = anaPiece, UserId = me, CreatedAt = DateTime.UtcNow });
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = me, TrackId = track.Id, PlayedAt = DateTime.UtcNow });
        TestDatabase.Context.ExcludedTracks.Add(new ExcludedTrack { UserId = me, TrackId = track.Id, CreatedAt = DateTime.UtcNow });
        TestDatabase.Context.Playlists.Add(new Playlist
        {
            Name = "Mine", Description = "", UserId = me,
            Tracks = [new PlaylistTrack { TrackId = track.Id, Position = 0 }],
        });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        var vector = Enumerable.Range(0, 1280).Select(i => i / 1280f).ToArray();
        await embeddings.InsertEmbeddingAsync(track.Id, vector);
        async Task AssertEmbeddingKept() =>
            Assert.Equal(vector, (await embeddings.GetEmbeddingsAsync([track.Id]))[track.Id]);

        await RunJoinSplitAlbums(CreateServices(embeddings).IndexerService);
        await AssertEmbeddingKept();

        Assert.Equal(oneScan, await AlbumsOf(old.Folder));
        var joined = await AlbumIdOf(old.Ana);
        Assert.Equal(added, (await TestDatabase.Context.Albums.SingleAsync(a => a.Id == joined)).CreatedAt);
        Assert.Equal([joined], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.TrackPlays.Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.ExcludedTracks.Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track.Id, await TestDatabase.Context.Set<PlaylistTrack>().Select(p => p.TrackId).SingleAsync());
        var cy = await TestDatabase.Context.Tracks.SingleAsync(t => t.Id == track.Id);
        Assert.Equal(("8A", 124.0), (cy.MusicalKey, (double?)cy.Bpm ?? 0));
        Assert.Equal(new AlbumCredit("Various Artists", ArtistRole.Main), (await AlbumCreditsOf(old.Ana))[0]);
        Assert.Equal([new AlbumCredit("Eve", ArtistRole.Main)], await AlbumCreditsOf(old.Ipod[0]));
        await AssertNoOrphans();
        var migrated = await StateOf(old.Library);

        // A scan right after reads no file and changes nothing
        await ScanLibrary(CreateServices(embeddings), old.Library);
        Assert.Equal(migrated, await StateOf(old.Library));
        await AssertEmbeddingKept();

        // Nor does one that reads every file again
        await TestDatabase.Context.AudioFiles.Where(f => f.LibraryId == old.Library.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(f => f.UpdatedAt, DateTime.MinValue));
        await ScanLibrary(CreateServices(embeddings), old.Library);
        Assert.Equal(migrated, await StateOf(old.Library));
        await AssertEmbeddingKept();
        Assert.Equal([joined], await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync());
        Assert.Equal(joined, await AlbumRedirects.Resolve(TestDatabase.Context, boPiece));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task JoinSplitAlbums_RunTwice_TheSecondChangesNothing()
    {
        var old = await ScanSplitLayouts();
        await SplitAsAnOldScan(old.Library);

        await RunJoinSplitAlbums();
        var first = await StateOf(old.Library);
        var redirects = await TestDatabase.Context.AlbumRedirects.AsNoTracking().OrderBy(r => r.FromAlbumId).ToListAsync();
        await RunJoinSplitAlbums();

        Assert.Equal(first, await StateOf(old.Library));
        Assert.Equal(redirects.Select(r => (r.FromAlbumId, r.ToAlbumId)),
            (await TestDatabase.Context.AlbumRedirects.AsNoTracking().OrderBy(r => r.FromAlbumId).ToListAsync())
            .Select(r => (r.FromAlbumId, r.ToAlbumId)));
    }

    [Fact]
    public async Task JoinSplitAlbums_StoppedAfterTheTracksMoved_TheNextRunFinishes()
    {
        var old = await ScanSplitLayouts();
        var oneScan = await AlbumsOf(old.Folder);
        await SplitAsAnOldScan(old.Library);

        // The tracks moved (one transaction), then a crash: empty albums, old credits, old search text
        await AlbumJoins.Apply(TestDatabase.Context, old.Library, NullLogger.Instance, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(oneScan, await AlbumsOf(old.Folder));
        Assert.True(await TestDatabase.Context.Albums.AnyAsync(a => !a.Tracks.Any()));

        await RunJoinSplitAlbums();

        Assert.Equal(oneScan, await AlbumsOf(old.Folder));
        await AssertNoOrphans();
        var joined = await TestDatabase.Context.Albums.SingleAsync(a => a.Id == AlbumIdOfSync(old.Ana));
        Assert.Contains("various artists", joined.SearchText);
        Assert.Contains("bo", joined.SearchText);
        Assert.Contains("cy", joined.SearchText);
    }

    [Fact]
    public async Task JoinSplitAlbums_Cancelled_ChangesNothing_AndRunsLater()
    {
        var old = await ScanSplitLayouts();
        var oneScan = await AlbumsOf(old.Folder);
        await SplitAsAnOldScan(old.Library);
        var split = await StateOf(old.Library);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunJoinSplitAlbums(cancellationToken: new CancellationToken(true)));
        Assert.Equal(split, await StateOf(old.Library));

        await RunJoinSplitAlbums();
        Assert.Equal(oneScan, await AlbumsOf(old.Folder));
    }

    [Fact]
    public async Task JoinSplitAlbums_FolderOffline_StillJoins()
    {
        var old = await ScanSplitLayouts();
        var oneScan = await AlbumsOf(old.Folder);
        await SplitAsAnOldScan(old.Library);
        Directory.Delete(old.Folder, true);

        await RunJoinSplitAlbums();

        Assert.Equal(oneScan, await AlbumsOf(old.Folder));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task JoinSplitAlbums_OldAlbumIds_OpenTheJoinedAlbum()
    {
        var old = await ScanSplitLayouts();
        await SplitAsAnOldScan(old.Library);
        var pieces = new[] { old.Ana, old.Bo, old.Cy, old.Ipod[0], old.Ipod[1], old.Summer[0], old.Summer[2] };
        var oldIds = new List<Guid>();
        foreach (var piece in pieces)
            oldIds.Add(await AlbumIdOf(piece));

        await RunJoinSplitAlbums();

        var library = CreateLibraryService();
        var favourites = new FavoritesService(TestDatabase.Context, Substitute.For<IArtworkMappingHelper>(), Substitute.For<IPlaylistService>());
        TestDatabase.SignIn();
        foreach (var (piece, oldId) in pieces.Zip(oldIds))
        {
            var now = await AlbumIdOf(piece);
            Assert.Equal(now, await AlbumRedirects.Resolve(TestDatabase.Context, oldId));
            Assert.Equal(now, (await library.GetAlbum(oldId))!.Id);
            Assert.Equal(FavoriteResult.Added, await favourites.AddAlbum(oldId));
        }
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(new[] { await AlbumIdOf(old.Ana), await AlbumIdOf(old.Ipod[0]), await AlbumIdOf(old.Summer[0]) }.Order(),
            (await TestDatabase.Context.FavoriteAlbums.Select(f => f.AlbumId).ToListAsync()).Order());
        Assert.Null(await AlbumRedirects.Resolve(TestDatabase.Context, Guid.NewGuid()));
        Assert.Null(await library.GetAlbum(Guid.NewGuid()));
    }

    [Fact]
    public async Task ScanLibrary_JoinThenSplit_OldIdsOpenTheirAlbumsAgain()
    {
        // Bo's year contradicts Ana's: two albums
        var folder = NewLibraryFolder();
        var library = LibraryAt(folder);
        var ana = await ItunesPiece(folder, "Ana", 1);
        var bo = await ItunesPiece(folder, "Bo", 2, year: 2006);
        await ScanLibrary(CreateServices(), library);
        var anaPiece = await AlbumIdOf(ana);
        var boPiece = await AlbumIdOf(bo);
        Assert.NotEqual(anaPiece, boPiece);

        // Bo's year fixed: one album, and Bo's old id opens it
        await TagRelease(bo, "Hits Mix", "Bo", "", 2, 2005);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();
        var joined = await AlbumIdOf(ana);
        Assert.Equal(joined, await AlbumIdOf(bo));
        Assert.Contains(joined, new[] { anaPiece, boPiece });
        var gone = joined == anaPiece ? boPiece : anaPiece;
        Assert.Equal(joined, await AlbumRedirects.Resolve(TestDatabase.Context, gone));
        Assert.Equal(joined, (await CreateLibraryService().GetAlbum(gone))!.Id);

        // The year contradicts again: the piece that went is back under its old id
        await TagRelease(bo, "Hits Mix", "Bo", "", 2, 2006);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(2, (await AlbumsOf(folder)).Count);
        Assert.Equal(gone, gone == boPiece ? await AlbumIdOf(bo) : await AlbumIdOf(ana));
        // The joined album's id opens the piece it kept (as a joined album it had another key)
        var kept = joined == boPiece ? bo : ana;
        Assert.Equal(await AlbumIdOf(kept), await AlbumRedirects.Resolve(TestDatabase.Context, joined));
        Assert.False(await TestDatabase.Context.AlbumRedirects.AnyAsync(r => r.FromAlbumId == gone));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task ScanLibrary_SplitBack_SkipsAnOldIdThatIsAnAlbumAgain()
    {
        var folder = NewLibraryFolder();
        var library = LibraryAt(folder);
        var ana = await ItunesPiece(folder, "Ana", 1);
        var bo = await ItunesPiece(folder, "Bo", 2);
        await ScanLibrary(CreateServices(), library);
        Assert.Equal(await AlbumIdOf(ana), await AlbumIdOf(bo));

        // An album of another library got its old id back, and the scan stopped before its redirect went
        var other = NewLibraryFolder();
        var ivy = CopyTestFile(Path.Combine(other, "Ivy", "Quiet Rooms"), 3, "01.flac");
        await TagRelease(ivy, "Quiet Rooms", "Ivy", "Ivy", 1, 2015);
        await ScanLibrary(CreateServices(), LibraryAt(other));
        var given = await AlbumIdOf(ivy);
        var own = await TestDatabase.Context.Tracks.AsNoTracking().SingleAsync(t => t.AudioFile.FilePath == ana);
        TestDatabase.Context.AlbumRedirects.Add(new AlbumRedirect
        {
            FromAlbumId = given, ToAlbumId = await AlbumIdOf(ana), Name = own.OwnAlbumName!, ReleaseYear = own.OwnReleaseYear,
            DiscTotal = own.OwnDiscTotal, TrackTotal = own.OwnTrackTotal, GroupKey = own.OwnGroupKey,
            CreatedAt = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
        });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        // Cy has Bo's number: Ana's piece is made again, with a new id
        await ItunesPiece(folder, "Cy", 2);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal(3, (await AlbumsOf(folder)).Count);
        Assert.NotEqual(given, await AlbumIdOf(ana));
        Assert.Equal(given, await AlbumIdOf(ivy));
        await AssertNoOrphans();
    }
}
