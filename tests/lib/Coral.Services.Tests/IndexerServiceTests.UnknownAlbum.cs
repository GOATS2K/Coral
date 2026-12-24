using System.Security.Cryptography;
using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Albums without a name (MusicLibrary.AlbumsWithoutName): the rules for each choice, and a change of it.</summary>
public partial class IndexerServiceTests
{
    private const string UnknownName = "Unknown Album";

    /// <summary>A loose file: no album tag.</summary>
    private async Task<string> Loose(string folder, string name, string artist, string title, byte[]? picture = null,
        string albumArtist = "", int year = 0)
    {
        var file = CopyTestFile(folder, 0, name);
        await Tag(file, "", artist, albumArtist, title, picture);
        if (year != 0)
        {
            var track = new ATL.Track(file) { Year = year };
            await track.SaveAsync();
        }
        return file;
    }

    private static MusicLibrary LibraryAt(string folder, AlbumsWithoutName choice)
    {
        var library = LibraryAt(folder);
        library.AlbumsWithoutName = choice;
        return library;
    }

    /// <summary>As the API saves a new choice, without the job.</summary>
    private async Task Choose(MusicLibrary library, AlbumsWithoutName choice)
    {
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id).ExecuteUpdateAsync(set => set
            .SetProperty(l => l.AlbumsWithoutName, choice).SetProperty(l => l.AlbumNamesPending, true));
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task Regroup(MusicLibrary library, CancellationToken cancellationToken = default)
    {
        await foreach (var _ in CreateServices().IndexerService.RegroupLooseFiles(library, null, cancellationToken)) { }
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task Change(MusicLibrary library, AlbumsWithoutName choice)
    {
        await Choose(library, choice);
        await Regroup(library);
        Assert.False(await Pending(library));
    }

    private Task<bool> Pending(MusicLibrary library) =>
        TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id).Select(l => l.AlbumNamesPending).SingleAsync();

    private async Task<Album> AlbumOf(string path) => await TestDatabase.Context.Tracks.AsNoTracking()
        .Where(t => t.AudioFile.FilePath == path).Select(t => t.Album).SingleAsync();

    private async Task Date(Guid albumId, DateTime added) =>
        await TestDatabase.Context.Albums.Where(a => a.Id == albumId).ExecuteUpdateAsync(set => set.SetProperty(a => a.CreatedAt, added));

    private static DateTime Day(int year, int day) => new(year, 1, day, 0, 0, 0, DateTimeKind.Utc);

    private async Task Favorite(Guid albumId, Guid user)
    {
        TestDatabase.Context.FavoriteAlbums.Add(new FavoriteAlbum { AlbumId = albumId, UserId = user, CreatedAt = Day(2025, 1) });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private Task<List<Guid>> FavoritesOf(Guid user) => TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters()
        .Where(f => f.UserId == user).OrderBy(f => f.AlbumId).Select(f => f.AlbumId).ToListAsync();

    private record TrackState(string Path, Guid Id, Guid AlbumId, string Album, int? Year, string? GroupKey, DateTime Added,
        string? Label, AlbumType? Type, int SortIndex, string SearchText, string AlbumSearchText, string AlbumArtists, string? Cover);

    /// <summary>Everything a user sees of these files' albums, by path.</summary>
    private async Task<List<TrackState>> StateOf(string root)
    {
        TestDatabase.Context.ChangeTracker.Clear();
        var tracks = await TestDatabase.Context.Tracks.AsNoTracking().Where(t => t.AudioFile.FilePath.StartsWith(root))
            .OrderBy(t => t.AudioFile.FilePath)
            .Select(t => new
            {
                t.AudioFile.FilePath, t.Id, t.AlbumId, t.Album.Name, t.Album.ReleaseYear, t.Album.GroupKey, t.Album.CreatedAt,
                Label = t.Album.Label != null ? t.Album.Label.Name : null, t.Album.Type, t.SortIndex, t.SearchText,
                AlbumText = t.Album.SearchText,
                Artists = t.Album.ArtistLinks.OrderBy(l => l.AppearanceOrder)
                    .Select(l => l.ArtistWithRole.Role + ":" + l.ArtistWithRole.Artist.Name).ToList(),
                Paths = t.Album.Artwork != null ? t.Album.Artwork.Paths : null,
            })
            .ToListAsync();
        return tracks.Select(t => new TrackState(t.FilePath, t.Id, t.AlbumId, t.Name, t.ReleaseYear, t.GroupKey, t.CreatedAt,
            t.Label, t.Type, t.SortIndex, t.SearchText, t.AlbumText, string.Join(", ", t.Artists),
            t.Paths?.First(p => p.Size == ArtworkSize.Original).Path is { } cover
                ? Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(cover)))
                : null)).ToList();
    }

    [Theory]
    [InlineData("Ana", "", "Ana")]
    [InlineData("Ana feat. Bo", "", "Ana")]
    [InlineData("Bo & Ana", "", "Ana & Bo")]
    [InlineData("Bo", "Ana", "Ana")]
    [InlineData("Ana", "Various Artists", "Ana")]
    [InlineData("VA", "", "Unknown Artist")]
    [InlineData("", "", "Unknown Artist")]
    public void UnknownAlbum_IsByTheAlbumArtist_ElseTheArtist(string artist, string albumArtist, string expected) =>
        Assert.Equal(expected, UnknownAlbum.Artist(albumArtist, artist, ArtistNameRules.None));

    [Fact]
    public void UnknownAlbum_FollowsTheArtistNameRules()
    {
        var rules = new ArtistNameRules(["Pola & Bryson"], new Dictionary<string, string> { ["ANA"] = "Ana" });
        Assert.Equal("Ana", UnknownAlbum.Artist(null, "ANA", rules));
        Assert.Equal("Pola & Bryson", UnknownAlbum.Artist(null, "Pola & Bryson", rules));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownAlbum_GroupsLooseFilesByArtist_WithoutAYearOrACover(bool changed)
    {
        var root = NewLibraryFolder();
        var ana = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One", year: 1999);
        var ana2 = await Loose(Path.Combine(root, "More"), "2.flac", "Ana feat. Bo", "Two", year: 2005);
        var bo = await Loose(Path.Combine(root, "Downloads"), "3.flac", "Bo", "Three");
        var byAna = await Loose(Path.Combine(root, "Downloads"), "4.flac", "Cy", "Four", albumArtist: "Ana");
        var nobody = await Loose(Path.Combine(root, "More"), "5.flac", "", "Five");
        await File.WriteAllBytesAsync(Path.Combine(root, "More", "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        var library = LibraryAt(root, changed ? AlbumsWithoutName.FolderName : AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        if (changed)
        {
            Assert.Equal("Downloads", (await AlbumOf(ana)).Name);
            await Change(library, AlbumsWithoutName.UnknownAlbum);
        }
        TestDatabase.Context.ChangeTracker.Clear();

        var album = await AlbumOf(ana);
        Assert.Equal(UnknownName, album.Name);
        Assert.Equal("Ana", album.AlbumArtistTag);
        Assert.Null(album.ReleaseYear);
        Assert.Null(album.LabelId);
        Assert.Null(album.CatalogNumber);
        Assert.False(album.IsCompilation);
        Assert.Equal(album.Id, await AlbumIdOf(ana2));
        Assert.Equal(album.Id, await AlbumIdOf(byAna));
        Assert.Contains(new AlbumCredit("Ana", ArtistRole.Main), await AlbumCreditsOf(ana));
        Assert.Single(await AlbumCreditsOf(ana), c => c.Role == ArtistRole.Main);
        Assert.NotEqual(album.Id, await AlbumIdOf(bo));
        Assert.Equal(UnknownName, (await AlbumOf(bo)).Name);
        Assert.Equal("Unknown Artist", (await AlbumOf(nobody)).AlbumArtistTag);
        foreach (var file in new[] { ana, bo, nobody })
            Assert.Null(await ArtworkColourOf(await AlbumIdOf(file)));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task UnknownAlbum_OfFiveArtists_IsNoCompilation()
    {
        var root = NewLibraryFolder();
        var file = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana & Bo & Cy & Di & Ed", "One");
        await ScanLibrary(CreateServices(), LibraryAt(root, AlbumsWithoutName.UnknownAlbum));
        Assert.Equal(AlbumType.Single, (await AlbumOf(file)).Type);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UnknownAlbum_KeepsTheRulesForPictures(bool changed)
    {
        var root = NewLibraryFolder();
        // Different pictures: each of these is its own album. The rest has none.
        var night = await Loose(Path.Combine(root, "Mixes"), "night.flac", "Ana", "Night", SolidPng(SkiaSharp.SKColors.Blue));
        var plain = await Loose(Path.Combine(root, "Mixes"), "plain.flac", "Ana", "Plain");
        // Two or more with one picture belong together
        var same1 = await Loose(Path.Combine(root, "Tape"), "1.flac", "Ana", "Side A", SolidPng(SkiaSharp.SKColors.Lime));
        var same2 = await Loose(Path.Combine(root, "Tape"), "2.flac", "Bo", "Side B", SolidPng(SkiaSharp.SKColors.Lime));
        // One alone, with a picture
        var lone = await Loose(Path.Combine(root, "Lone"), "lone.flac", "Bo", "Lone Tune", SolidPng(SkiaSharp.SKColors.Yellow));
        var library = LibraryAt(root, changed ? AlbumsWithoutName.FolderName : AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        var before = await StateOf(root);
        if (changed)
        {
            Assert.Equal("Lone", await AlbumNameOf(lone));
            await Change(library, AlbumsWithoutName.UnknownAlbum);
        }
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.Equal("Night", await AlbumNameOf(night));
        Assert.True(IsBlue(await ArtworkColourOf(await AlbumIdOf(night))));
        Assert.Equal(UnknownName, await AlbumNameOf(plain));
        Assert.Null(await ArtworkColourOf(await AlbumIdOf(plain)));
        Assert.Equal("Tape", await AlbumNameOf(same1));
        Assert.Equal(await AlbumIdOf(same1), await AlbumIdOf(same2));
        Assert.True(IsGreen(await ArtworkColourOf(await AlbumIdOf(same1))));
        Assert.Equal("Lone Tune", await AlbumNameOf(lone));
        Assert.True(IsYellow(await ArtworkColourOf(await AlbumIdOf(lone))));
        if (changed)
        {
            // The ones that don't move are as they were, to the last field
            var after = await StateOf(root);
            foreach (var path in new[] { night, same1, same2 })
                Assert.Equal(before.Single(t => t.Path == path), after.Single(t => t.Path == path));
        }
        await AssertNoOrphans();
    }

    [Fact]
    public async Task UnknownAlbum_AnUntaggedFileInAReleasesFolder_StaysInTheRelease()
    {
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Tides");   // named as its album: read again when stored without OwnAlbumTagged
        for (var i = 0; i < 2; i++)
            await Tag(CopyTestFile(folder, i, $"0{i + 1}.flac"), "Tides", "Ana", "Ana", $"Tide {i}");
        var bonus = await Loose(folder, "03 bonus.flac", "Ana", "Bonus");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(root))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        var before = await StateOf(root);

        await Change(library, AlbumsWithoutName.UnknownAlbum);

        Assert.Equal("Tides", await AlbumNameOf(bonus));
        Assert.Equal(before, await StateOf(root));
    }

    /// <summary>Folders of every kind, and one tagged album. Returns the root.</summary>
    private async Task<string> EveryKindOfFolder()
    {
        var root = NewLibraryFolder();
        await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One", year: 1999);
        await Loose(Path.Combine(root, "Downloads"), "2.flac", "Bo", "Two", year: 2005);
        await Loose(Path.Combine(root, "Downloads"), "3.flac", "", "Three");
        await Loose(Path.Combine(root, "Images"), "1.flac", "Ana", "Four");
        await Loose(Path.Combine(root, "Images"), "2.flac", "Ana", "Five");
        await File.WriteAllBytesAsync(Path.Combine(root, "Images", "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        await Loose(Path.Combine(root, "Mixes"), "night.flac", "Ana", "Night", SolidPng(SkiaSharp.SKColors.Blue));
        await Loose(Path.Combine(root, "Mixes"), "plain.flac", "Bo", "Plain");
        await Loose(Path.Combine(root, "Tape"), "1.flac", "Ana", "Side A", SolidPng(SkiaSharp.SKColors.Lime));
        await Loose(Path.Combine(root, "Tape"), "2.flac", "Bo", "Side B", SolidPng(SkiaSharp.SKColors.Lime));
        await Loose(Path.Combine(root, "Lone"), "lone.flac", "Bo", "Lone Tune", SolidPng(SkiaSharp.SKColors.Red));
        // Loose files of two years beside a tagged one: two folder albums, as a scan of the whole folder makes them
        await Loose(Path.Combine(root, "Mixed"), "1.flac", "Ana", "Six", year: 1999);
        await Loose(Path.Combine(root, "Mixed"), "2.flac", "Ana", "Seven", year: 2005);
        await Tag(CopyTestFile(Path.Combine(root, "Mixed"), 1, "3.flac"), "A Single", "Cy", "Cy", "Eight");
        await Tag(CopyTestFile(Path.Combine(root, "Tides"), 1, "1.flac"), "Tides", "Cy", "Cy", "Shore", SolidPng(SkiaSharp.SKColors.Red));
        return root;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // as an older Coral stored them
    public async Task ThereAndBack_IsAsItWas(bool storedByAnOlderCoral)
    {
        var root = await EveryKindOfFolder();
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        if (storedByAnOlderCoral)
        {
            var own = Path.Combine(root, "Mixes", "night.flac");   // an album of its own came with OwnAlbumTagged
            await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(root) && t.AudioFile.FilePath != own)
                .ExecuteUpdateAsync(set => set.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        }
        var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => new { f, At = File.GetLastWriteTimeUtc(f), Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) }).ToList();
        // Each album its own date. Two users: one likes two folder albums whose tracks meet on Ana's Unknown Album
        var day = 1;
        foreach (var album in (await StateOf(root)).Select(t => t.AlbumId).Distinct())
            await Date(album, Day(2024, day++));
        var downloads = await AlbumIdOf(Path.Combine(root, "Downloads", "1.flac"));
        var images = await AlbumIdOf(Path.Combine(root, "Images", "1.flac"));
        var tape = await AlbumIdOf(Path.Combine(root, "Tape", "1.flac"));
        var me = TestDatabase.SignIn();
        var friend = TestDatabase.SignIn("friend", UserRole.User);
        await Favorite(downloads, me);
        await Favorite(images, me);
        await Favorite(tape, me);
        await Favorite(images, friend);
        var track = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == Path.Combine(root, "Images", "2.flac"))
            .Select(t => t.Id).SingleAsync();
        TestDatabase.Context.TrackPlays.Add(new TrackPlay { UserId = me, TrackId = track, PlayedAt = DateTime.UtcNow });
        TestDatabase.Context.Playlists.Add(new Playlist
        {
            Name = "Mine", Description = "", UserId = me, Tracks = [new PlaylistTrack { TrackId = track, Position = 0 }],
        });
        await TestDatabase.Context.SaveChangesAsync();
        var before = await StateOf(root);
        var mine = await FavoritesOf(me);
        var theirs = await FavoritesOf(friend);
        var named = await AlbumOf(Path.Combine(root, "Tides", "1.flac"));

        for (var round = 0; round < 2; round++)
        {
            await Change(library, AlbumsWithoutName.UnknownAlbum);

            var there = await StateOf(root);
            Assert.Equal(before.Select(t => t.Id), there.Select(t => t.Id));
            var unknown = await AlbumOf(Path.Combine(root, "Images", "1.flac"));
            Assert.Equal(UnknownName, unknown.Name);
            // The oldest date of the albums its tracks came from; the old id opens it
            Assert.Equal(before.Where(t => t.Album is "Downloads" or "Images" or "Mixed").Min(t => t.Added), unknown.CreatedAt);
            Assert.Equal(unknown.Id, await AlbumRedirects.Resolve(TestDatabase.Context, images));
            Assert.Contains(unknown.Id, await FavoritesOf(me));
            Assert.Contains(tape, await FavoritesOf(me));
            Assert.Equal([unknown.Id], await FavoritesOf(friend));
            Assert.Empty(there.Where(t => t.Album == UnknownName && t.Cover != null));
            await AssertNoOrphans();

            await Change(library, AlbumsWithoutName.FolderName);

            Assert.Equal(before, await StateOf(root));
            Assert.Equal(mine, await FavoritesOf(me));
            Assert.Equal(theirs, await FavoritesOf(friend));
            Assert.NotNull(await AlbumRedirects.Resolve(TestDatabase.Context, unknown.Id));
            await AssertNoOrphans();
        }

        Assert.Equal(track, await TestDatabase.Context.TrackPlays.Where(p => p.UserId == me).Select(p => p.TrackId).SingleAsync());
        Assert.Equal(track, await TestDatabase.Context.Set<PlaylistTrack>().Where(p => p.Playlist.UserId == me).Select(p => p.TrackId).SingleAsync());
        var namedAfter = await AlbumOf(Path.Combine(root, "Tides", "1.flac"));
        Assert.Equal(named.UpdatedAt, namedAfter.UpdatedAt);
        Assert.Equal(files, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(f => new { f, At = File.GetLastWriteTimeUtc(f), Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))) }).ToList());
    }

    private record Grouping(string Path, string Album, int? Year, string? GroupKey, string? Cover, AlbumType? Type, int SortIndex, string Artists);

    [Theory]
    [InlineData(AlbumsWithoutName.UnknownAlbum)]
    [InlineData(AlbumsWithoutName.FolderName)]
    public async Task AChange_GivesTheAlbumsOfAFirstScan(AlbumsWithoutName choice)
    {
        var root = await EveryKindOfFolder();
        var other = choice == AlbumsWithoutName.UnknownAlbum ? AlbumsWithoutName.FolderName : AlbumsWithoutName.UnknownAlbum;
        async Task<List<Grouping>> Groupings() => (await StateOf(root)).Select(t =>
            new Grouping(t.Path, t.Album, t.Year, t.GroupKey, t.Cover, t.Type, t.SortIndex, t.AlbumArtists)).ToList();

        var changed = LibraryAt(root, other);
        await ScanLibrary(CreateServices(), changed);
        await Change(changed, choice);
        var afterChange = await Groupings();

        await TestDatabase.Context.Tracks.Where(t => t.AudioFile.LibraryId == changed.Id).ExecuteDeleteAsync();
        await TestDatabase.Context.MusicLibraries.Where(l => l.Id == changed.Id).ExecuteDeleteAsync();
        await TestDatabase.Context.Albums.Where(a => !a.Tracks.Any()).ExecuteDeleteAsync();
        await TestDatabase.Context.AlbumRedirects.ExecuteDeleteAsync();
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(CreateServices(), LibraryAt(root, choice));

        Assert.Equal(await Groupings(), afterChange);
    }

    [Fact]
    public async Task TwoFoldersShareAnUnknownAlbum_OneGoesBack()
    {
        var me = TestDatabase.SignIn();
        var first = NewLibraryFolder();
        var second = NewLibraryFolder();
        var one = await Loose(Path.Combine(first, "Downloads"), "1.flac", "Ana", "One");
        var two = await Loose(Path.Combine(second, "Loose"), "2.flac", "Ana", "Two");
        var firstLibrary = LibraryAt(first);
        var secondLibrary = LibraryAt(second, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), firstLibrary);
        await ScanLibrary(CreateServices(), secondLibrary);
        var downloads = await AlbumIdOf(one);
        await Favorite(downloads, me);

        await Change(firstLibrary, AlbumsWithoutName.UnknownAlbum);
        var shared = await AlbumIdOf(two);
        Assert.Equal(shared, await AlbumIdOf(one));
        Assert.Equal([shared], await FavoritesOf(me));

        await Change(firstLibrary, AlbumsWithoutName.FolderName);
        Assert.Equal(downloads, await AlbumIdOf(one));
        Assert.Equal(shared, await AlbumIdOf(two));
        // The shared album has tracks, so it keeps its favourite; the folder album has its own back
        Assert.Equal(new[] { downloads, shared }.Order(), (await FavoritesOf(me)).Order());
    }

    [Fact]
    public async Task AFavouriteRemovedMeanwhile_DoesNotComeBack()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await Favorite(await AlbumIdOf(one), me);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await TestDatabase.Context.FavoriteAlbums.IgnoreQueryFilters().Where(f => f.UserId == me).ExecuteDeleteAsync();

        await Change(library, AlbumsWithoutName.FolderName);

        Assert.Empty(await FavoritesOf(me));
    }

    [Fact]
    public async Task ARedirectWithoutADateOrUsers_GivesTheTracksOldestDate_AndMovesTheFavourite()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var downloads = await AlbumIdOf(one);
        await Favorite(downloads, me);
        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await TestDatabase.Context.AlbumRedirects.ExecuteUpdateAsync(set => set
            .SetProperty(r => r.AlbumAddedAt, (DateTime?)null).SetProperty(r => r.FavoritedBy, (List<Guid>?)null));
        await Date(await AlbumIdOf(one), Day(2020, 5));

        await Change(library, AlbumsWithoutName.FolderName);

        var album = await AlbumOf(one);
        Assert.Equal(downloads, album.Id);
        Assert.Equal(Day(2020, 5), album.CreatedAt);
        Assert.Equal([downloads], await FavoritesOf(me));
    }

    [Fact]
    public async Task AStopInTheMiddle_LeavesNoFolderHalfMoved_AndTheNextScanDoesTheRest()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var files = new List<string>();
        for (var folder = 0; folder < 4; folder++)
            for (var i = 0; i < 3; i++)
                files.Add(await Loose(Path.Combine(root, $"Folder {folder}"), $"{i}.flac", $"Artist {i}", $"Tune {folder}-{i}"));
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var before = await StateOf(root);
        await Favorite(before[0].AlbumId, me);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);

        using var stop = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            var events = 0;
            await foreach (var _ in CreateServices().IndexerService.RegroupLooseFiles(library, null, stop.Token))
                if (++events == 4) stop.Cancel();   // in the second folder
        });

        var halfway = await StateOf(root);
        Assert.Equal(6, halfway.Count(t => t.Album == UnknownName));
        Assert.All(halfway.GroupBy(t => Path.GetDirectoryName(t.Path)), g => Assert.Single(g.Select(t => t.Album == UnknownName).Distinct()));
        Assert.True(await Pending(library));
        // What moved is complete: the old id opens the new album, and the favourite went along
        Assert.NotNull(await AlbumRedirects.Resolve(TestDatabase.Context, before[0].AlbumId));
        Assert.Single(await FavoritesOf(me));
        await AssertNoOrphans();

        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));

        var after = await StateOf(root);
        Assert.All(after, t => Assert.Equal(UnknownName, t.Album));
        Assert.Equal(3, after.Select(t => t.AlbumId).Distinct().Count());
        Assert.False(await Pending(library));

        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(before.Select(t => t.AlbumId), (await StateOf(root)).Select(t => t.AlbumId));
        Assert.Equal([before[0].AlbumId], await FavoritesOf(me));
    }

    [Theory]
    [InlineData(false)]   // the folder is gone
    [InlineData(true)]    // an empty mount folder is left
    public async Task ADriveThatIsGone_MovesNothing_AndTheNextScanDoesIt(bool emptyFolderLeft)
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        await Loose(Path.Combine(root, "Downloads"), "2.flac", "Bo", "Two");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var before = await StateOf(root);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);
        Directory.Move(root, root + "-away");
        if (emptyFolderLeft) Directory.CreateDirectory(root);

        await Regroup(library);
        await ScanLibrary(CreateServices(), library);
        Assert.Equal(before, await StateOf(root));
        Assert.True(await Pending(library));

        if (emptyFolderLeft) Directory.Delete(root);
        Directory.Move(root + "-away", root);
        TestDatabase.Context.ChangeTracker.Clear();
        await ScanLibrary(CreateServices(), library);
        Assert.Equal(UnknownName, await AlbumNameOf(one));
        Assert.False(await Pending(library));
    }

    [Fact]
    public async Task AChoiceChangedWhileTheJobRuns_StaysPending()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);

        await foreach (var _ in CreateServices().IndexerService.RegroupLooseFiles(library))
            await Choose(library, AlbumsWithoutName.FolderName);
        Assert.True(await Pending(library));

        await Regroup(library);
        Assert.Equal("Downloads", await AlbumNameOf(one));
        Assert.False(await Pending(library));
    }

    [Fact]
    public async Task AFileChangedMeanwhile_IsStillFoundByTheNextScan()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var lastScan = await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id).Select(l => l.LastScan).SingleAsync();
        await Tag(one, "", "Ana", "", "Renamed");
        File.SetLastWriteTimeUtc(one, DateTime.UtcNow.AddMinutes(1));

        await Change(library, AlbumsWithoutName.UnknownAlbum);
        Assert.Equal(lastScan, await TestDatabase.Context.MusicLibraries.Where(l => l.Id == library.Id).Select(l => l.LastScan).SingleAsync());
        await ScanLibrary(CreateServices(), library);

        Assert.Equal("Renamed", await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == one).Select(t => t.Title).SingleAsync());
        Assert.Equal(UnknownName, await AlbumNameOf(one));
    }

    [Fact]
    public async Task ANewLooseFile_JoinsItsArtistsUnknownAlbum()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var library = LibraryAt(root, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        var album = await AlbumOf(one);
        var two = await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two", year: 2010);

        await ScanLibrary(CreateServices(), library);

        Assert.Equal(album.Id, await AlbumIdOf(two));
        Assert.Equal(album.SearchText, (await AlbumOf(two)).SearchText);
    }

    [Fact]
    public async Task ArtistNamesMergedAndUndone_RegroupTheUnknownAlbums()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Zana", "One");
        var two = await Loose(Path.Combine(root, "Downloads"), "2.flac", "ZANA", "Two");
        var library = LibraryAt(root, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();
        var before = await StateOf(root);
        Assert.NotEqual(before[0].AlbumId, before[1].AlbumId);
        // The test's own transaction is open, and the service opens one: run it on the rules directly
        var rule = new ArtistNameRule
        {
            Id = Guid.NewGuid(), Kind = ArtistNameRuleKind.Merge, Name = "Zana", ArtistId = Guid.NewGuid(),
            Entries = [new ArtistNameRuleEntry { Id = Guid.NewGuid(), ArtistId = Guid.NewGuid(), Name = "ZANA", Alias = true }],
        };
        TestDatabase.Context.ArtistNameRules.Add(rule);
        await TestDatabase.Context.SaveChangesAsync();

        await Regroup(library);
        Assert.Equal(before[0].AlbumId, await AlbumIdOf(two));
        Assert.Equal(await AlbumIdOf(one), await AlbumIdOf(two));

        await TestDatabase.Context.ArtistNameRules.Where(r => r.Id == rule.Id).ExecuteDeleteAsync();
        await Regroup(library);
        Assert.Equal(before.Select(t => t.AlbumId), (await StateOf(root)).Select(t => t.AlbumId));
    }
}
