using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>The library changed on the server: the open page shows it in place, and others when they show again.</summary>
[Collection(nameof(Snapshots))]
public class LibraryUpdateTests
{
    private static readonly Guid AlbumId = Guid.NewGuid();
    private static readonly SimpleArtistDto Artist = new() { Id = Guid.NewGuid(), Name = "Artist", Favorited = false };

    private static AlbumDto Album(IReadOnlyList<SimpleTrackDto> tracks, string name = "Album", Guid? id = null) => new()
    {
        Id = id ?? AlbumId, Name = name, Artists = [Artist], Tracks = tracks, Genres = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    private static SimpleAlbumDto Simple(string name, Guid? id = null) => new()
    {
        Id = id ?? Guid.NewGuid(), Name = name, Artists = [Artist], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    private static List<SimpleTrackDto> Tracks(int count) =>
        Enumerable.Range(1, count).Select(i => Make.Track($"Track {i}", AlbumId) with { TrackNumber = i }).ToList();

    private static ICoralApi Api(AlbumDto album)
    {
        var api = Make.Api();
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(album);
        api.RecommendationsForAlbum(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.Artist(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Artist.Id, Name = Artist.Name, Favorited = false, Releases = [Simple("Another"), Simple("And another")], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        return api;
    }

    private static IEnumerable<Button> Rows(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr") && b.DataContext is TrackRowViewModel);

    private static Task Settle(Func<bool>? until = null) => ServerModeViewTests.Pump(until ?? (() => false), TimeSpan.FromMilliseconds(until is null ? 300 : 5000));

    [AvaloniaFact]
    public async Task ANewTitleShowsInTheSameRowWithFocusAndScrollKept()
    {
        var tracks = Tracks(40);
        var api = Api(Album(tracks));
        var ui = await ViewShell.Create(api);
        var window = ui.Window();
        try
        {
            ui.Shell.OpenAlbum(AlbumId);
            await Settle(() => Rows(window).Count() >= 20);
            var page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
            ui.Shell.Play(tracks, 10, new Playback.PlaybackContext(Playback.PlaybackContextKind.Album, AlbumId));
            await Settle();
            var scroll = Rows(window).First().GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.Offset = new Vector(0, 400);
            await Settle();
            var button = Rows(window).Single(r => r.DataContext == page.Tracks[12]);
            Assert.True(button.Focus());
            await Settle();
            var offset = scroll.Offset;
            var loading = false;
            page.PropertyChanged += (_, e) => loading |= e.PropertyName is nameof(PageViewModel.ShowLoading) or nameof(PageViewModel.IsLoading);

            tracks[12] = tracks[12] with { Title = "A corrected title" };
            api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(Album(tracks, "A corrected album"));
            ui.Shell.LibraryChanged();
            await Settle(() => page.Title == "A corrected album");
            await Settle();

            Assert.Contains(button.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "A corrected title");
            Assert.True(button.IsFocused);
            Assert.True(offset.Y > 0);
            Assert.Equal(offset, scroll.Offset);
            Assert.True(page.Tracks[10].IsPlaying);
            Assert.False(ui.Shell.Player.Paused);
            Assert.False(loading);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task NewTagsShowOnThePlayingTrackAndUpNext_AndTheMusicGoesOn()
    {
        var tracks = Tracks(3);
        var api = Api(Album(tracks));
        var ui = await ViewShell.Create(api);
        var player = ui.Player;
        ui.Shell.Play(tracks, 0, new Playback.PlaybackContext(Playback.PlaybackContextKind.Album, AlbumId));
        player.Position = 42;
        var entries = player.Queue.Select(q => q.Id).ToList();
        IReadOnlyList<SimpleTrackDto> now =
        [
            tracks[1] with { Title = "Another title" },
            tracks[0] with { Title = "A corrected title", Artists = [tracks[0].Artists[0] with { Name = "A corrected artist" }] },
        ];
        api.ReadTracks(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(now));

        ui.Shell.LibraryChanged();
        await Settle(() => ui.Shell.NowPlaying.Title == "A corrected title");

        Assert.Equal("A corrected title", ui.Shell.NowPlaying.Title);
        Assert.Equal("A corrected artist", ui.Shell.NowPlaying.Artist);
        Assert.Equal(["Another title", "Track 3"], ui.Shell.NowPlaying.UpNext.Select(r => r.Title));
        Assert.Equal(entries, player.Queue.Select(q => q.Id));
        Assert.Equal(42, player.Position);
        Assert.False(player.Paused);
    }

    [AvaloniaFact]
    public async Task ARefreshWithNothingNewReplacesNoRowOrCard()
    {
        var api = Api(Album(Tracks(5)));
        var albums = Enumerable.Range(1, 14).Select(i => Simple($"Album {i:00}")).ToList();
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums.ToList());
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums.ToList());
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(_ => albums.Skip(3).ToList());
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        var ui = await ViewShell.Create(api);
        var album = new AlbumPageViewModel(ui.Shell, AlbumId);
        var home = new HomePageViewModel(ui.Shell);
        var all = new AlbumsPageViewModel(ui.Shell);
        var artist = new ArtistPageViewModel(ui.Shell, Artist.Id, Artist.Name);
        foreach (var page in new PageViewModel[] { album, home, all, artist })
        {
            await page.EnsureLoaded();
            await page.Extras;
        }
        object[] before = [.. album.Tracks, .. album.Sections, .. home.Sections, .. home.Sections.SelectMany(s => s.Cards), .. all.Cards, .. artist.Releases];
        Assert.True(before.Length > 20);
        ui.Shell.LibraryChanged();

        foreach (var page in new PageViewModel[] { album, home, all, artist })
        {
            await page.EnsureLoaded();
            await page.Extras;
        }

        object[] after = [.. album.Tracks, .. album.Sections, .. home.Sections, .. home.Sections.SelectMany(s => s.Cards), .. all.Cards, .. artist.Releases];
        Assert.Equal(before.Length, after.Length);
        Assert.All(before.Zip(after), p => Assert.Same(p.First, p.Second));
    }

    [AvaloniaFact]
    public async Task APageBehindTheOpenOneShowsTheChangeOnBack()
    {
        var api = Api(Album(Tracks(3)));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        var ui = await ViewShell.Create(api);
        ui.Shell.OpenAlbum(AlbumId);
        var page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
        await Settle(() => page.Title == "Album");
        ui.Shell.GoAlbumsCommand.Execute(null);
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(Album(Tracks(3), "New name"));
        ui.Shell.LibraryChanged();
        await Settle();
        Assert.Equal("Album", page.Title);

        ui.Shell.GoBackCommand.Execute(null);
        await Settle(() => page.Title == "New name");

        Assert.Same(page, ui.Shell.CurrentPage);
        Assert.Equal("New name", page.Title);
    }

    [AvaloniaFact]
    public async Task FocusAsksAgainOnlyAfterAWhileAndLaterForTheWholeLibrary()
    {
        var api = Api(Album(Tracks(3)));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        var ui = await ViewShell.Create(api);
        var now = DateTime.UtcNow;
        ui.Shell.Now = () => now;
        int Calls(string name) => api.ReceivedCalls().Count(c => c.GetMethodInfo().Name == name);
        async Task Focus(double seconds)
        {
            now += TimeSpan.FromSeconds(seconds);
            ui.Shell.WindowFocused();
            await Settle();
        }

        ui.Shell.OpenAlbum(AlbumId);
        await Settle();
        await Focus(10);
        Assert.Equal(1, Calls(nameof(ICoralApi.Album)));
        await Focus(25);
        Assert.Equal(2, Calls(nameof(ICoralApi.Album)));

        ui.Shell.GoAlbumsCommand.Execute(null);
        await Settle();
        await Focus(60);
        Assert.Equal(1, Calls(nameof(ICoralApi.AllAlbums)));
        await Focus(300);
        Assert.Equal(2, Calls(nameof(ICoralApi.AllAlbums)));
    }

    [AvaloniaFact]
    public async Task SearchChangesOnlyWithANewAnswer()
    {
        var api = Api(Album(Tracks(3)));
        var name = "Before";
        var id = Guid.NewGuid();
        api.Search(default!, default, default, default).ReturnsForAnyArgs(_ => new SearchResult
        {
            Artists = [], Tracks = [], Albums = [Simple(name, id)], TotalArtists = 0, TotalAlbums = 1, TotalTracks = 0,
        });
        var ui = await ViewShell.Create(api);
        ui.Shell.SearchText = "be";
        var page = (SearchPageViewModel)ui.Shell.CurrentPage!;
        await Settle(() => page.Albums.Count == 1);
        await Settle();
        var card = page.Albums[0];

        await page.Refresh();
        await Settle();
        Assert.Same(card, page.Albums[0]);

        name = "After";
        await page.Refresh();
        Assert.Equal("After", Assert.Single(page.Albums).Title);
    }

    [AvaloniaFact]
    public async Task AFailedRefreshLeavesThePage()
    {
        var api = Api(Album(Tracks(3)));
        var ui = await ViewShell.Create(api);
        ui.Shell.OpenAlbum(AlbumId);
        var page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
        await Settle(() => page.Title == "Album");
        api.Album(AlbumId, Arg.Any<CancellationToken>()).ThrowsAsync(CoralApiException.UnreachableServer(new HttpRequestException("gone")));

        await page.Refresh();

        Assert.Null(page.Error);
        Assert.Equal("Album", page.Title);
        Assert.Equal(3, page.Tracks.Count);
    }

    [AvaloniaFact]
    public async Task AnAlbumWithANewIdIsFoundByItsTracks()
    {
        var tracks = Tracks(3);
        var api = Api(Album(tracks));
        var ui = await ViewShell.Create(api);
        ui.Shell.OpenAlbum(AlbumId);
        var page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
        await Settle(() => page.Title == "Album");
        var id = Guid.NewGuid();
        api.Album(AlbumId, Arg.Any<CancellationToken>()).ThrowsAsync(new CoralApiException(new ApiError { Error = "Album not found" }, HttpStatusCode.NotFound));
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Album(tracks, "Renamed", id));
        api.AllTracks(Arg.Any<CancellationToken>()).Returns(tracks.Select(t => new TrackDto
        {
            Id = t.Id, Title = t.Title, DurationInSeconds = 1, TrackNumber = 1, DiscNumber = 1, Artists = [], Album = Simple("Renamed", id), Genres = [],
            Favorited = false, Format = t.Format,
        }).ToList());

        ui.Shell.LibraryChanged();
        await Settle(() => page.Title == "Renamed");

        Assert.Equal("Renamed", page.Title);
        Assert.Equal(id, page.Id);
    }
}
