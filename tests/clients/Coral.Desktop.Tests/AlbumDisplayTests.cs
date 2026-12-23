using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Album cards, track numbers and disc order.</summary>
public class AlbumDisplayTests
{
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();

    public AlbumDisplayTests()
    {
        _player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-album-display-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static SimpleAlbumDto Album(int year, AlbumType? type = null) => new()
    {
        Id = Guid.NewGuid(), Name = "Collection", ReleaseYear = year, Type = type, CreatedAt = DateTimeOffset.Now, Favorited = false,
        Artists = [new SimpleArtistDto { Id = Guid.NewGuid(), Name = "Satl", Favorited = false }],
    };

    [Fact]
    public void AlbumCardsShowArtistAndYear()
    {
        var card = _shell.AlbumCard(Album(2024));
        Assert.Equal("Satl", card.Subtitle);
        Assert.Equal(" · 2024", card.Year);
    }

    /// <summary>A scan can show an album before its artists are set.</summary>
    [Fact]
    public void AlbumsWithoutAnArtistShowTheYearAlone()
    {
        var album = Album(2013) with { Artists = [] };
        Assert.Equal("2013", _shell.AlbumCard(album).Year);
        Assert.Equal("2013", album.ArtistAndYear());
        Assert.Equal("2013", DiscographyPageViewModel.Subtitle("Appears on", album));
        Assert.Equal("Satl · 2013", Album(2013).ArtistAndYear());
        Assert.Equal("Satl", Album(0).ArtistAndYear());
        Assert.Equal("Album", RecentSearches.Album(album).Subtitle);
    }

    [Fact]
    public void AlbumCardsWithoutAYearShowTheArtistOnly() => Assert.False(_shell.AlbumCard(Album(0)).HasYear);

    [Fact]
    public void AGivenSubtitleKeepsItsOwnYear() => Assert.Null(_shell.AlbumCard(Album(2024), "Album · 2024").Year);

    [Fact]
    public void CompilationsReadVariousArtistsTitleCased() =>
        Assert.Equal("Various Artists", Album(2024, AlbumType.Compilation).ArtistLine());

    [Fact]
    public async Task AnUntaggedTrackShowsNoNumber()
    {
        var id = Guid.NewGuid();
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Artists = [], // no More by section to stub
            Tracks = [Make.Track("Untagged", id) with { TrackNumber = 0 }, Make.Track("Two", id) with { TrackNumber = 2 }],
        });
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        Assert.Equal(["", "2"], page.Tracks.Select(t => t.Number));
    }

    [Fact]
    public async Task ACompilationsVariousArtistsIsPlainTextNotALink()
    {
        var id = Guid.NewGuid();
        var artist = new SimpleArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false };
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [], Type = AlbumType.Compilation,
            Artists = [artist], Tracks = [Make.Track("One", id) with { TrackNumber = 1 }],
        });
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        Assert.Equal("Various Artists", page.ArtistLine);
        Assert.False(page.ArtistLinks);
        page.OpenArtistCommand.Execute(null);
        Assert.Null(_shell.Modal);
    }

    [Fact]
    public async Task AMultiDiscAlbumHeadsEachDiscAndAOneDiscAlbumDoesnt()
    {
        var id = Guid.NewGuid();
        SimpleTrackDto T(string name, int disc, int number) => Make.Track(name, id) with { DiscNumber = disc, TrackNumber = number };
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Artists = [], Tracks = [T("2-1", 2, 1), T("1-2", 1, 2), T("1-1", 1, 1), T("2-2", 2, 2)],
        });
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        Assert.Equal(["1-1", "1-2", "2-1", "2-2"], page.Tracks.Select(r => r.Title));
        Assert.Equal(["1", "2", "1", "2"], page.Tracks.Select(r => r.Number));
        Assert.Equal(["Disc 1", null, "Disc 2", null], page.Tracks.Select(r => r.DiscHeader));
        Assert.Equal(8, page.Tracks[0].DiscHeaderMargin.Top);
        Assert.Equal(24, page.Tracks[2].DiscHeaderMargin.Top);

        var one = Guid.NewGuid();
        _api.Album(one, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = one, Name = "B", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Artists = [], Tracks = [T("a", 0, 1), T("b", 1, 2)], // an untagged disc (0) is disc 1
        });
        var single = new AlbumPageViewModel(_shell, one);
        await single.EnsureLoaded();
        Assert.All(single.Tracks, r => Assert.False(r.HasDiscHeader));
    }

    [Fact]
    public async Task AnAlbumCountsAsLoadedBeforeItsSlowSectionsArrive()
    {
        var id = Guid.NewGuid();
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Artists = [], Tracks = [Make.Track("One", id) with { TrackNumber = 1 }],
        });
        var similar = new TaskCompletionSource<IReadOnlyList<AlbumRecommendationDto>>();
        _api.RecommendationsForAlbum(id, Arg.Any<CancellationToken>()).Returns(similar.Task);
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        Assert.False(page.IsLoading);
        Assert.Single(page.Tracks);
        Assert.False(page.Extras.IsCompleted);

        similar.SetResult([]);
        await page.Extras;
        Assert.Empty(page.Sections);
    }

    [Fact]
    public async Task MoreByGetsTheRuleOnceSonicallySimilarIsAboveIt()
    {
        var id = Guid.NewGuid();
        var artist = new SimpleArtistDto { Id = Guid.NewGuid(), Name = "X", Favorited = false };
        SimpleAlbumDto Other(string name) => new()
        {
            Id = Guid.NewGuid(), Name = name, ReleaseYear = 2020, Type = AlbumType.Album, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Artists = [artist],
        };
        _api.Album(id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = id, Name = "A", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [], Type = AlbumType.Album,
            Artists = [artist], Tracks = [Make.Track("One", id) with { TrackNumber = 1 }],
        });
        _api.Artist(artist.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = artist.Id, Name = "X", Favorited = false, Releases = [Other("B")], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        var similar = new TaskCompletionSource<IReadOnlyList<AlbumRecommendationDto>>();
        _api.RecommendationsForAlbum(id, Arg.Any<CancellationToken>()).Returns(similar.Task);
        var page = new AlbumPageViewModel(_shell, id);
        await page.EnsureLoaded();
        await Task.Delay(50);
        // More by alone: no rule above it.
        Assert.False(Assert.Single(page.Sections).RuleAbove);

        similar.SetResult([new AlbumRecommendationDto { Album = Other("C"), SimilarityPercentage = 90, SimilarityLabel = "Very similar" }]);
        await page.Extras;
        Assert.Equal([false, true], page.Sections.Select(s => s.RuleAbove));
    }

    [Fact]
    public void AlbumsPlayInDiscThenTrackOrderWithUntaggedTracksAtTheirIndex()
    {
        var id = Guid.NewGuid();
        IReadOnlyList<SimpleTrackDto> tracks =
        [
            Make.Track("d2t1", id) with { DiscNumber = 2, TrackNumber = 1 },
            Make.Track("d1t3", id) with { DiscNumber = 1, TrackNumber = 3 },
            Make.Track("d1-untagged", id) with { DiscNumber = 1, TrackNumber = 0 },
            Make.Track("d1t1", id) with { DiscNumber = 1, TrackNumber = 1 },
        ];
        // The untagged track is 3rd in the album, so it sorts as number 3, after the tagged 3.
        Assert.Equal(["d1t1", "d1t3", "d1-untagged", "d2t1"], tracks.AlbumOrder().Select(t => t.Title));
    }

    [Fact]
    public void TheServersSortIndexWinsWhenEveryTrackHasOne()
    {
        IReadOnlyList<SimpleTrackDto> tracks =
        [
            Make.Track("b") with { TrackNumber = 1, SortIndex = 1 },
            Make.Track("a") with { TrackNumber = 2, SortIndex = 0 },
        ];
        Assert.Equal(["a", "b"], tracks.AlbumOrder().Select(t => t.Title));
    }

    [Fact]
    public void AMissingDiscTagCountsAsDiscOne()
    {
        IReadOnlyList<SimpleTrackDto> tracks =
        [
            Make.Track("d1t2") with { DiscNumber = 1, TrackNumber = 2 },
            Make.Track("d0t1") with { DiscNumber = 0, TrackNumber = 1 },
        ];
        Assert.Equal(["d0t1", "d1t2"], tracks.AlbumOrder().Select(t => t.Title));
    }
}
