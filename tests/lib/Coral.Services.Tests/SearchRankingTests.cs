using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Models;
using Coral.TestProviders;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

public class SearchRankingTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private ISearchService SearchService => new SearchService(
        TestDatabase.Context,
        Substitute.For<IFavoritedMappingHelper>());

    private Artist AddArtist(string name)
    {
        var artist = new Artist { Name = name, SearchText = name.ToLowerInvariant(), CreatedAt = DateTime.UtcNow };
        TestDatabase.Context.Artists.Add(artist);
        return artist;
    }

    private Album AddAlbum(string name, Artist artist)
    {
        var album = new Album
        {
            Name = name,
            Artists = [new ArtistWithRole { Artist = artist, Role = ArtistRole.Main }],
            SearchText = $"{name} {artist.Name}".ToLowerInvariant(),
            CreatedAt = DateTime.UtcNow,
        };
        TestDatabase.Context.Albums.Add(album);
        return album;
    }

    private Track AddTrack(string title, Album album, Artist artist)
    {
        var track = new Track
        {
            Title = title,
            Album = album,
            Artists = [new ArtistWithRole { Artist = artist, Role = ArtistRole.Main }],
            SearchText = $"{title} {artist.Name} {album.Name}".ToLowerInvariant(),
            CreatedAt = DateTime.UtcNow,
            AudioFile = new AudioFile
            {
                FilePath = "",
                AudioMetadata = new AudioMetadata { Codec = "FLAC" },
                Library = new MusicLibrary { LibraryPath = "" },
            },
        };
        TestDatabase.Context.Tracks.Add(track);
        return track;
    }

    private async Task Save() => await TestDatabase.Context.SaveChangesAsync();

    [Fact]
    public async Task Search_ReturnsTracksInBm25Order_NotDatabaseOrder()
    {
        var artist = AddArtist("Someone");
        var album = AddAlbum("Something", artist);
        // bm25 ranks shorter texts with the term higher; add the longest first
        var titles = Enumerable.Range(0, 6)
            .Select(i => "zephyr " + string.Join(' ', Enumerable.Repeat("filler", i * 3)))
            .ToList();
        foreach (var title in Enumerable.Reverse(titles))
        {
            AddTrack(title, album, artist);
        }
        await Save();

        var result = await SearchService.Search("zephyr", 0, 50, SearchType.Tracks);

        Assert.Equal(titles, result.Data.Tracks.Select(t => t.Title));
    }

    [Fact]
    public async Task Search_ArtistNamedExactly_IsTopResult()
    {
        var artist = AddArtist("Zephyrine");
        var album = AddAlbum("Winds", artist);
        AddTrack("Zephyrine Dream", album, artist);
        AddTrack("Zephyrine Night", album, artist);
        await Save();

        var result = await SearchService.Search("zephyrine");

        Assert.Equal(SearchResultKind.Artist, result.Data.TopResult!.Kind);
        Assert.Equal(artist.Id, result.Data.TopResult.Artist!.Id);
    }

    [Fact]
    public async Task Search_AlbumNamedExactly_BeatsArtistAndTracksThatOnlyStartWithIt()
    {
        var artist = AddArtist("Quartzlightning");
        var album = AddAlbum("Quartzlight", artist);
        AddTrack("Quartzlight Reprise", album, artist);
        await Save();

        var result = await SearchService.Search("quartzlight");

        Assert.Equal(SearchResultKind.Album, result.Data.TopResult!.Kind);
        Assert.Equal(album.Id, result.Data.TopResult.Album!.Id);
    }

    [Fact]
    public async Task Search_TrackNamedExactly_BeatsArtistThatOnlyStartsWithIt()
    {
        var artist = AddArtist("Obsidianne");
        var album = AddAlbum("Stones", artist);
        var track = AddTrack("Obsidian", album, artist);
        await Save();

        var result = await SearchService.Search("Obsidian");

        Assert.Equal(SearchResultKind.Track, result.Data.TopResult!.Kind);
        Assert.Equal(track.Id, result.Data.TopResult.Track!.Id);
    }

    [Fact]
    public async Task Search_NoExactName_PrefersArtistStartingWithQuery()
    {
        var artist = AddArtist("Nebulon");
        var album = AddAlbum("Clouds", artist);
        AddTrack("Nebulous Thoughts", album, artist);
        await Save();

        var result = await SearchService.Search("nebu");

        Assert.Equal(SearchResultKind.Artist, result.Data.TopResult!.Kind);
        Assert.Equal(artist.Id, result.Data.TopResult.Artist!.Id);
    }

    [Fact]
    public async Task Search_AllType_RanksAlbumsAndArtistsOverEveryMatchingTrack_OnFirstPageOnly()
    {
        var albums = new List<Album>();
        for (var i = 0; i < 3; i++)
        {
            var artist = AddArtist($"Performer {i}");
            var album = AddAlbum($"Collection {i}", artist);
            albums.Add(album);
            AddTrack($"Halcyon {i}", album, artist);
        }
        await Save();

        var first = await SearchService.Search("halcyon", 0, 1);
        var second = await SearchService.Search("halcyon", 1, 1);

        var allAlbums = await SearchService.Search("halcyon", 0, 10, SearchType.Albums);

        Assert.Single(first.Data.Tracks);
        // capped at limit, but counted and ranked over all three matching tracks, not just this page's one
        Assert.Single(first.Data.Albums);
        Assert.Equal(3, first.Data.TotalAlbums);
        Assert.Equal(3, first.Data.TotalArtists);
        Assert.Equal(albums.Select(a => a.Id).Order(), allAlbums.Data.Albums.Select(a => a.Id).Order());
        Assert.Equal(3, first.TotalRecords);
        Assert.Equal(2, first.AvailableRecords);
        Assert.NotNull(first.Data.TopResult);

        Assert.Single(second.Data.Tracks);
        Assert.NotEqual(first.Data.Tracks[0].Id, second.Data.Tracks[0].Id);
        Assert.Empty(second.Data.Albums);
        Assert.Empty(second.Data.Artists);
        Assert.Null(second.Data.TopResult);
        Assert.Equal(3, second.Data.TotalAlbums);
    }

    [Fact]
    public async Task Search_DirectAlbumMatches_ComeBeforeAlbumsFoundThroughTracks()
    {
        var artist = AddArtist("Someone");
        var throughTrack = AddAlbum("Assorted", artist);
        AddTrack("Meridian Song", throughTrack, artist);
        var direct = AddAlbum("Meridian", artist);
        await Save();

        var result = await SearchService.Search("meridian");

        Assert.Equal([direct.Id, throughTrack.Id], result.Data.Albums.Select(a => a.Id));
    }

    [Fact]
    public async Task Search_AlbumsType_PagesAlbumsAndCountsThem()
    {
        var artist = AddArtist("Someone");
        for (var i = 0; i < 5; i++)
        {
            AddAlbum($"Solstice {i}", artist);
        }
        await Save();

        var first = await SearchService.Search("solstice", 0, 2, SearchType.Albums);
        var last = await SearchService.Search("solstice", 4, 2, SearchType.Albums);

        Assert.Equal(2, first.Data.Albums.Count);
        Assert.Empty(first.Data.Tracks);
        Assert.Empty(first.Data.Artists);
        Assert.Null(first.Data.TopResult);
        Assert.Equal(5, first.TotalRecords);
        Assert.Equal(3, first.AvailableRecords);
        Assert.Single(last.Data.Albums);
        Assert.Equal(0, last.AvailableRecords);
        Assert.Empty(first.Data.Albums.Select(a => a.Id).Intersect(last.Data.Albums.Select(a => a.Id)));
    }

    [Fact]
    public async Task Search_TracksByTheArtist_RankAboveTitleMatches()
    {
        var halogenyx = AddArtist("Halogenyx");
        var other = AddArtist("Somebody");
        var ownAlbum = AddAlbum("A Rather Long Album Name With Many Words", halogenyx);
        var otherAlbum = AddAlbum("Other", other);
        // Long texts: on bm25 alone these would rank below the short "(feat. Halogenyx)" title
        var tekina = AddTrack("Tekina Extended Version Of The Original Long Title", ownAlbum, halogenyx);
        var onlyEver = AddTrack("Only Ever Kind Extended Version Of The Original Title", ownAlbum, halogenyx);
        var featured = AddTrack("Short (feat. Halogenyx)", otherAlbum, other);
        featured.Artists.Add(new ArtistWithRole { Artist = halogenyx, Role = ArtistRole.Guest });
        var titleOnly = AddTrack("Halogenyx", otherAlbum, other);
        await Save();

        var result = await SearchService.Search("halogenyx", 0, 50, SearchType.Tracks);
        var ids = result.Data.Tracks.Select(t => t.Id).ToList();

        Assert.Equal(new[] { tekina.Id, onlyEver.Id }.Order(), ids.Take(2).Order());
        Assert.Equal(featured.Id, ids[2]);
        Assert.Equal(titleOnly.Id, ids[3]);
    }
}
