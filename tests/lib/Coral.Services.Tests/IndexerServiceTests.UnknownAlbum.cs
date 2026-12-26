using System.Security.Cryptography;
using Coral.Database.Models;
using Coral.Services.DataMigrations;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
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

    /// <summary>A cover saved with Only Coral for the album of these files.</summary>
    private async Task ChooseCover(byte[] picture, params string[] files)
    {
        var album = await AlbumIdOf(files[0]);
        var name = Coral.Services.Tagging.CoverStore.Add(picture);
        foreach (var file in files)
        {
            var track = await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == file).Select(t => t.Id).SingleAsync();
            TestDatabase.Context.TagOverrides.Add(new TagOverride
            {
                TrackId = track, Key = Coral.Services.Tagging.TagKeys.Cover, Value = Coral.Services.Tagging.CoverRows.Value(album, name),
            });
        }
        await new ArtworkService(TestDatabase.Context, Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtworkService>.Instance)
            .Show(album, Coral.Services.Tagging.CoverStore.PathOf(name));
        TestDatabase.Context.ChangeTracker.Clear();
    }

    private async Task<bool> ShowsCover(string file, byte[] picture)
    {
        var album = await AlbumIdOf(file);
        var artwork = await TestDatabase.Context.Artworks.AsNoTracking().SingleOrDefaultAsync(a => a.AlbumId == album);
        return artwork != null && ArtworkImage.SamePicture(artwork.GetPath(ArtworkSize.Original)!, picture);
    }

    /// <summary>A folder's cover chosen in Coral is there again after a switch to Unknown Album and back, also when its files went to two albums.</summary>
    [Fact]
    public async Task ChangeThereAndBack_KeepsACoverChosenInCoral()
    {
        var root = NewLibraryFolder();
        var ana = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var bo = await Loose(Path.Combine(root, "Downloads"), "2.flac", "Bo", "Two");
        var library = LibraryAt(root, AlbumsWithoutName.FolderName);
        await ScanLibrary(CreateServices(), library);
        var blue = SolidPng(SkiaSharp.SKColors.Blue);
        await ChooseCover(blue, ana, bo);

        await Change(library, AlbumsWithoutName.UnknownAlbum);
        Assert.NotEqual(await AlbumIdOf(ana), await AlbumIdOf(bo));
        Assert.False(await ShowsCover(ana, blue));

        await Change(library, AlbumsWithoutName.FolderName);
        Assert.Equal(await AlbumIdOf(ana), await AlbumIdOf(bo));
        Assert.True(await ShowsCover(ana, blue));
    }

    /// <summary>An album that gets a new id by the change keeps its cover at once, before any scan.</summary>
    [Fact]
    public async Task Change_KeepsACoverChosenInCoral_OnTheNewAlbum()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var two = await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two");
        var library = LibraryAt(root, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), library);
        var old = await AlbumIdOf(one);
        var blue = SolidPng(SkiaSharp.SKColors.Blue);
        await ChooseCover(blue, one, two);

        await Change(library, AlbumsWithoutName.FolderName);

        Assert.NotEqual(old, await AlbumIdOf(one));
        Assert.True(await ShowsCover(one, blue));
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

    /// <summary>These files as an older Coral stored them, then #475's data migration, as at the start of an upgrade.</summary>
    private async Task UpgradeFromAnOlderCoral(string root)
    {
        await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath.StartsWith(root))
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.OwnAlbumTagged, (bool?)null));
        TestDatabase.Context.ChangeTracker.Clear();
        var provider = new ServiceCollection().AddSingleton(TestDatabase.Context).AddLogging().BuildServiceProvider();
        await new ReadReleaseTags().Run(provider, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    [Theory]
    [InlineData("Tides", "Ana", false)]                // the folder is named as its album
    [InlineData("Tides", "", false)]                   // and no album artist: the folder album has the same key
    [InlineData("Ana - Tides (2020)", "Ana", false)]
    [InlineData("Ana - Tides (2020)", "", false)]
    [InlineData("Ana - Tides (2020)", "Ana", true)]    // with a picture, it would be an album of its own
    public async Task AnAdoptedFile_StaysInTheRelease_AfterTheReleaseTagsMigration(string folderName, string albumArtist, bool picture)
    {
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, folderName);
        for (var i = 0; i < 2; i++)
            await Tag(CopyTestFile(folder, i, $"0{i + 1}.flac"), "Tides", "Ana", albumArtist, $"Tide {i}");
        var bonus = await Loose(folder, "03 bonus.flac", "Ana", "Bonus", picture ? SolidPng(SkiaSharp.SKColors.Blue) : null);
        var loose = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await UpgradeFromAnOlderCoral(root);
        Assert.False(await TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == bonus).Select(t => t.OwnAlbumTagged).SingleAsync());
        var before = await StateOf(root);
        Assert.Equal("Tides", before.Single(t => t.Path == bonus).Album);

        await Change(library, AlbumsWithoutName.UnknownAlbum);

        Assert.Equal(UnknownName, await AlbumNameOf(loose));
        Assert.Equal(before.Where(t => t.Path != loose), (await StateOf(root)).Where(t => t.Path != loose));

        await Change(library, AlbumsWithoutName.FolderName);

        Assert.Equal(before, await StateOf(root));
    }

    [Fact]
    public async Task LooseFilesBesideATaggedAlbumNamedAsTheFolder_StillMove_AfterTheReleaseTagsMigration()
    {
        // More loose files than tagged ones: the folder is no release, and the loose ones share its album by name only
        var root = NewLibraryFolder();
        var folder = Path.Combine(root, "Tides");
        var tagged = CopyTestFile(folder, 1, "1.flac");
        await Tag(tagged, "Tides", "Cy", "", "Shore");
        var loose = await Loose(folder, "2.flac", "Ana", "Two");
        var loose2 = await Loose(folder, "3.flac", "Ana", "Three");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await UpgradeFromAnOlderCoral(root);

        await Change(library, AlbumsWithoutName.UnknownAlbum);

        Assert.Equal("Tides", await AlbumNameOf(tagged));
        Assert.Equal(UnknownName, await AlbumNameOf(loose));
        Assert.Equal(UnknownName, await AlbumNameOf(loose2));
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
        // The service also marks the tracks whose album has another artist now
        Task ToGroupAgain() => TestDatabase.Context.Tracks.Where(t => t.AudioFile.FilePath == two)
            .ExecuteUpdateAsync(set => set.SetProperty(t => t.GroupedBy, (AlbumsWithoutName?)null));
        await ToGroupAgain();

        await Regroup(library);
        Assert.Equal(before[0].AlbumId, await AlbumIdOf(two));
        Assert.Equal(await AlbumIdOf(one), await AlbumIdOf(two));

        await TestDatabase.Context.ArtistNameRules.Where(r => r.Id == rule.Id).ExecuteDeleteAsync();
        await ToGroupAgain();
        await Regroup(library);
        Assert.Equal(before.Select(t => t.AlbumId), (await StateOf(root)).Select(t => t.AlbumId));
    }

    /// <summary>
    /// Runs until this many events and leaves it there, as a kill does: nothing after the last saved move happens, not
    /// even the end that a stop still gets.
    /// </summary>
    private async Task Kill(IAsyncEnumerable<IndexEvent> run, int afterEvents)
    {
        var events = run.GetAsyncEnumerator();
        for (var i = 0; i < afterEvents; i++)
            Assert.True(await events.MoveNextAsync());
        TestDatabase.Context.ChangeTracker.Clear();
    }

    [Theory]
    [InlineData(1, false)]    // in the first folder
    [InlineData(4, false)]    // in the second one
    [InlineData(9, false)]    // every track moved, and nothing after that
    [InlineData(4, true)]     // a scan comes before the job
    [InlineData(9, true)]
    public async Task AKillInTheMiddle_LosesNoRedirectFavouriteOrDate(int afterEvents, bool scanNext)
    {
        var me = TestDatabase.SignIn();
        var friend = TestDatabase.SignIn("friend", UserRole.User);
        var root = NewLibraryFolder();
        for (var folder = 0; folder < 3; folder++)
        {
            for (var i = 0; i < 3; i++)
                await Loose(Path.Combine(root, $"Folder {folder}"), $"{i}.flac", i == 2 ? "Bo" : "Ana", $"Tune {folder}-{i}");
            await File.WriteAllBytesAsync(Path.Combine(root, $"Folder {folder}", "cover.jpg"), SolidPng(SkiaSharp.SKColors.Yellow));
        }
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        var day = 1;
        foreach (var album in (await StateOf(root)).Select(t => t.AlbumId).Distinct())
            await Date(album, Day(2024, day++));
        var before = await StateOf(root);
        var folders = before.Select(t => t.AlbumId).Distinct().ToList();
        await Favorite(folders[0], me);
        await Favorite(folders[1], friend);

        async Task ChangeWithAKill(AlbumsWithoutName choice)
        {
            await Choose(library, choice);
            await Kill(CreateServices().IndexerService.RegroupLooseFiles(library), afterEvents);
            Assert.True(await Pending(library));
            if (scanNext)
            {
                // It deletes the track of a file that is gone, and with it every album without tracks
                File.Delete(Path.Combine(root, "Gone", "1.flac"));
                await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));
                TestDatabase.Context.ChangeTracker.Clear();
            }
            else
            {
                await Regroup(library);
            }
            Assert.False(await Pending(library));
            Assert.Empty(await TestDatabase.Context.AlbumMoves.ToListAsync());
            await AssertNoOrphans();
        }

        if (scanNext)
        {
            await Tag(CopyTestFile(Path.Combine(root, "Gone"), 1, "1.flac"), "Gone", "Cy", "Cy", "Away");
            await ScanLibrary(CreateServices(), library);
            before = (await StateOf(root)).Where(t => t.Album != "Gone").ToList();
        }
        await ChangeWithAKill(AlbumsWithoutName.UnknownAlbum);

        var there = await StateOf(root);
        Assert.All(there, t => Assert.Equal(UnknownName, t.Album));
        Assert.All(there, t => Assert.Equal(Day(2024, 1), t.Added));
        Assert.All(there, t => Assert.Null(t.Cover));
        var ana = there[0].AlbumId;
        foreach (var folder in folders)
            Assert.Equal(ana, await AlbumRedirects.Resolve(TestDatabase.Context, folder));
        Assert.Equal([ana], await FavoritesOf(me));
        Assert.Equal([ana], await FavoritesOf(friend));

        await ChangeWithAKill(AlbumsWithoutName.FolderName);

        Assert.Equal(before, await StateOf(root));
        Assert.Equal([folders[0]], await FavoritesOf(me));
        Assert.Equal([folders[1]], await FavoritesOf(friend));
        Assert.NotNull(await AlbumRedirects.Resolve(TestDatabase.Context, ana));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]   // another file is gone: the next scan first deletes every album without tracks
    public async Task AKillInTheMiddleOfAScan_LosesNoRedirectOrFavourite(bool anotherFileGone)
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = CopyTestFile(Path.Combine(root, "Tides"), 1, "1.flac");
        var two = CopyTestFile(Path.Combine(root, "Tides"), 1, "2.flac");
        var other = CopyTestFile(Path.Combine(root, "Other"), 1, "1.flac");
        await Tag(one, "Tides", "Cy", "Cy", "Shore");
        await Tag(two, "Tides", "Cy", "Cy", "Reef");
        await Tag(other, "Other", "Di", "Di", "Else");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();
        var old = await AlbumIdOf(one);
        await Favorite(old, me);
        foreach (var file in new[] { one, two })
        {
            await Tag(file, "High Tides", "Cy", "Cy", "Renamed");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(1));
        }

        var services = CreateServices();
        var stored = await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id);
        await Kill(services.IndexerService.IndexDirectoryGroups(services.DirectoryScanner.ScanLibrary(stored), stored, CancellationToken.None), 2);
        if (anotherFileGone) File.Delete(other);
        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();

        var renamed = await AlbumOf(one);
        Assert.Equal("High Tides", renamed.Name);
        Assert.Equal(renamed.Id, await AlbumRedirects.Resolve(TestDatabase.Context, old));
        Assert.Equal([renamed.Id], await FavoritesOf(me));
        Assert.Empty(await TestDatabase.Context.AlbumMoves.ToListAsync());
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AStoppedScan_ThenARegroupWithoutMoves_KeepsTheEmptiedAlbumsRedirect()
    {
        var me = TestDatabase.SignIn();
        var root = NewLibraryFolder();
        var one = CopyTestFile(Path.Combine(root, "Tides"), 1, "1.flac");
        await Tag(one, "Tides", "Cy", "Cy", "Shore");
        // Loose files that stay one album with either choice
        await Loose(Path.Combine(root, "Tape"), "1.flac", "Ana", "Side A", SolidPng(SkiaSharp.SKColors.Lime));
        await Loose(Path.Combine(root, "Tape"), "2.flac", "Bo", "Side B", SolidPng(SkiaSharp.SKColors.Lime));
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        TestDatabase.Context.ChangeTracker.Clear();
        var old = await AlbumIdOf(one);
        await Favorite(old, me);
        await Tag(one, "High Tides", "Cy", "Cy", "Shore");
        File.SetLastWriteTimeUtc(one, DateTime.UtcNow.AddMinutes(1));

        using var stop = new CancellationTokenSource();
        var services = CreateServices();
        var stored = await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await foreach (var _ in services.IndexerService.IndexDirectoryGroups(services.DirectoryScanner.ScanLibrary(stored), stored, stop.Token))
                stop.Cancel();
            await services.IndexerService.FinalizeIndexing(stored, stop.Token);
        });
        TestDatabase.Context.ChangeTracker.Clear();
        var renamed = await AlbumIdOf(one);
        Assert.NotEqual(old, renamed);
        // The emptied album is still there, beside its redirect
        Assert.True(await TestDatabase.Context.Albums.AnyAsync(a => a.Id == old));
        Assert.True(await TestDatabase.Context.AlbumRedirects.AnyAsync(r => r.FromAlbumId == old));

        await Change(library, AlbumsWithoutName.UnknownAlbum);
        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();

        Assert.False(await TestDatabase.Context.Albums.AnyAsync(a => a.Id == old));
        Assert.Equal(renamed, await AlbumRedirects.Resolve(TestDatabase.Context, old));
        Assert.Equal([renamed], await FavoritesOf(me));
        await AssertNoOrphans();
    }

    [Fact]
    public async Task AFileThatCantBeReadNow_KeepsTheChoicePending_AndTheNextScanGroupsIt()
    {
        var root = NewLibraryFolder();
        var one = await Loose(Path.Combine(root, "Downloads"), "1.flac", "Ana", "One");
        var busy = await Loose(Path.Combine(root, "Downloads"), "2.flac", "Ana", "Two");
        var library = LibraryAt(root);
        await ScanLibrary(CreateServices(), library);
        await Choose(library, AlbumsWithoutName.UnknownAlbum);

        // Another program has it open for itself
        await using (new FileStream(busy, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await Regroup(library);

        Assert.Equal(UnknownName, await AlbumNameOf(one));
        Assert.Equal("Downloads", await AlbumNameOf(busy));
        Assert.True(await Pending(library));

        await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));
        TestDatabase.Context.ChangeTracker.Clear();
        Assert.Equal(await AlbumIdOf(one), await AlbumIdOf(busy));
        Assert.Equal(UnknownName, await AlbumNameOf(busy));
        Assert.False(await Pending(library));
    }

    [Theory]
    [InlineData(AlbumsWithoutName.UnknownAlbum, false)]
    [InlineData(AlbumsWithoutName.UnknownAlbum, true)]
    [InlineData(AlbumsWithoutName.FolderName, false)]
    [InlineData(AlbumsWithoutName.FolderName, true)]
    public async Task AlbumsWithoutAName_GetNoLabelNumberUpcOrDate(AlbumsWithoutName choice, bool changed)
    {
        var root = NewLibraryFolder();
        var files = new List<string>();
        for (var i = 0; i < 3; i++)
        {
            var file = await Loose(Path.Combine(root, "Downloads"), $"{i}.flac", "Ana", $"Tune {i}");
            var tags = new ATL.Track(file) { Publisher = "Alpha Records", CatalogNumber = "ALPHA-1", Date = new DateTime(2021, 5, 14) };
            tags.AdditionalFields["UPC"] = "11111111";
            await tags.SaveAsync();
            files.Add(file);
        }
        var other = choice == AlbumsWithoutName.UnknownAlbum ? AlbumsWithoutName.FolderName : AlbumsWithoutName.UnknownAlbum;
        var library = LibraryAt(root, changed ? other : choice);
        await ScanLibrary(CreateServices(), library);
        if (changed) await Change(library, choice);
        TestDatabase.Context.ChangeTracker.Clear();

        for (var round = 0; round < 2; round++)
        {
            var album = await AlbumOf(files[0]);
            Assert.Equal(choice == AlbumsWithoutName.UnknownAlbum ? UnknownName : "Downloads", album.Name);
            // A folder album keeps its files' year, as its key has it. An Unknown Album has none
            Assert.Equal(new ReleaseValues(null, null, null, choice == AlbumsWithoutName.UnknownAlbum ? null : "2021"),
                await ReleaseValuesOf(album.Id));
            Assert.DoesNotContain("alpha", album.SearchText);
            // The track keeps its own, and search finds it by them
            var track = await TestDatabase.Context.Tracks.AsNoTracking().SingleAsync(t => t.AudioFile.FilePath == files[0]);
            Assert.Equal("ALPHA-1", track.OwnCatalogNumber);
            Assert.Equal("2021-05-14", track.OwnReleaseDate);
            Assert.Contains("alpha records alpha-1 11111111", track.SearchText);
            Assert.Contains(album.Name.ToLowerInvariant(), track.SearchText);
            // And after the next scan
            await ScanLibrary(CreateServices(), await TestDatabase.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == library.Id));
            TestDatabase.Context.ChangeTracker.Clear();
        }
    }
}
