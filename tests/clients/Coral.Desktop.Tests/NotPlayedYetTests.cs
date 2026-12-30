using System.Net;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Home's "Not played yet": albums the server's history has no play of, not on Home already, 12 at most.</summary>
[Collection(nameof(Snapshots))]
public class NotPlayedYetTests
{
    private const string Row = "Not played yet";

    private static readonly ArtworkDto Art = new() { Small = "/a?size=Small", Medium = "/a?size=Medium", Original = "/a?size=Original", Colors = [] };

    private static SimpleAlbumDto Album(string name, bool cover = true) => new()
    {
        Id = Guid.NewGuid(), Name = name, ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
        Artists = [new SimpleArtistDto { Id = Guid.NewGuid(), Name = "Someone", Favorited = false }],
        Artworks = cover ? Art : null,
    };

    private static RecentlyPlayedDto Played(SimpleAlbumDto a) => new()
    {
        Kind = RecentlyPlayedKind.Album, Id = a.Id, Name = a.Name, Subtitle = "", Artworks = [], LastPlayedAt = DateTimeOffset.UnixEpoch,
    };

    private static RecentlyPlayedDto PlaylistEntry(Guid id) => new()
    {
        Kind = RecentlyPlayedKind.Playlist, Id = id, Name = "Mix", Subtitle = "", Artworks = [], LastPlayedAt = DateTimeOffset.UnixEpoch,
    };

    private static ICoralApi Api(IReadOnlyList<SimpleAlbumDto> all, IReadOnlyList<SimpleAlbumDto> recent,
        IReadOnlyList<RecentlyPlayedDto>? history = null, IReadOnlyList<SimpleAlbumDto>? most = null, IReadOnlyList<SimpleAlbumDto>? newToYou = null)
    {
        var api = Make.Api();
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult(recent));
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(most ?? []));
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>(
            (newToYou ?? []).Select(a => new AlbumRecommendationDto { Album = a, SimilarityPercentage = 90, SimilarityLabel = "Very similar" }).ToList()));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult(all));
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(history ?? []));
        return api;
    }

    private static async Task<HomePageViewModel> Home(ShellViewModel shell)
    {
        shell.GoHomeCommand.Execute(null);
        var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
        await Pump(() => home is { IsLoading: false });
        return home;
    }

    private static async Task Pump(Func<bool> until)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            if (until()) return;
            await Task.Delay(10);
        }
        Assert.Fail("timed out");
    }

    private static List<string>? Names(HomePageViewModel home) =>
        home.Sections.FirstOrDefault(s => s.Title == Row)?.Cards.Select(c => c.Title).ToList();

    [AvaloniaFact]
    public async Task ShowsUnplayedAlbumsWithACover()
    {
        var recent = Album("Recent");
        var played = Album("Played");
        var fromPlaylist = Album("Played from a playlist");
        var unplayed = Album("Unplayed");
        var noCover = Album("No cover", cover: false);
        var playlist = Guid.NewGuid();
        var api = Api([recent, played, fromPlaylist, unplayed, noCover], [recent], [Played(played), PlaylistEntry(playlist)]);
        var ui = await ViewShell.Create(api, name: "not-played");

        var home = await Home(ui.Shell);

        Assert.Null(home.Error);
        var names = Names(home);
        Assert.NotNull(names);
        // The history's playlist entry hides nothing: an album played only from a playlist still shows (accepted limit).
        Assert.Equal(["Played from a playlist", "Unplayed"], names.Order());
        await api.Received().RecentlyPlayed(100, Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task LeavesOutAlbumsOnHomeAndSitsAfterNewToYou()
    {
        var recent = Enumerable.Range(0, 13).Select(i => Album($"Recent {i}")).ToList();
        // In Most played, with plays older than the 100 recent entries: not in the history it reads.
        var most = Enumerable.Range(0, 13).Select(i => Album($"Most {i}")).ToList();
        var forYou = Enumerable.Range(0, 13).Select(i => Album($"New {i}")).ToList();
        var other = Album("Other");
        var all = recent.Concat(most).Concat(forYou).Append(other).ToList();
        var ui = await ViewShell.Create(Api(all, recent, most: most, newToYou: forYou), name: "not-played");

        var home = await Home(ui.Shell);

        // Only the 13th of Recently added is left: Home shows 12 of them, and all it gets for the other rows.
        Assert.Equal(["Other", "Recent 12"], Names(home)!.Order());
        Assert.Equal(["Recently added", "Most played", "New to you", Row], home.Sections.Select(s => s.Title));
    }

    [AvaloniaFact]
    public async Task ShowsTwelveAtMost()
    {
        var all = Enumerable.Range(0, 20).Select(i => Album($"Album {i}")).ToList();
        var ui = await ViewShell.Create(Api(all, [all[0]]), name: "not-played");

        var home = await Home(ui.Shell);

        Assert.Equal(12, Names(home)!.Count);
        Assert.DoesNotContain("Album 0", Names(home)!);
    }

    [AvaloniaFact]
    public async Task HiddenWhenEveryAlbumWasPlayed()
    {
        var all = Enumerable.Range(0, 8).Select(i => Album($"Album {i}")).ToList();
        var ui = await ViewShell.Create(Api(all, all, all.Select(Played).ToList()), name: "not-played");

        var home = await Home(ui.Shell);

        Assert.Null(home.Error);
        Assert.Null(Names(home));
        Assert.Contains(home.Sections, s => s.Title == "Recently added");
    }

    [AvaloniaFact]
    public async Task StaysTheSameWhenComingBackAndChangesWithANewRun()
    {
        var all = Enumerable.Range(0, 30).Select(i => Album($"Album {i}")).ToList();
        var api = Api(all, [all[0]]);
        var ui = await ViewShell.Create(api, name: "not-played");
        ui.Shell.SampleSeed = 1;

        var first = Names(await Home(ui.Shell));
        ui.Shell.GoAlbumsCommand.Execute(null);
        Assert.IsNotType<HomePageViewModel>(ui.Shell.CurrentPage);
        var again = Names(await Home(ui.Shell));

        Assert.Equal(first, again);

        // A new app run picks a new seed: another set or order.
        var next = await ViewShell.Create(api, name: "not-played");
        next.Shell.SampleSeed = 2;
        Assert.NotEqual(first, Names(await Home(next.Shell)));
    }

    [Fact]
    public void AnAlbumPlayedElsewhereKeepsTheOthersInPlace()
    {
        var all = Enumerable.Range(0, 30).Select(i => Album($"Album {i}")).ToList();
        var before = HomePageViewModel.NotPlayedYet(all, [], new HashSet<Guid>(), 7);
        var after = HomePageViewModel.NotPlayedYet(all, [Played(before[2])], new HashSet<Guid>(), 7);

        Assert.Equal(before.Where((_, i) => i != 2), after.Take(11));
        Assert.DoesNotContain(before[2], after);
    }

    [AvaloniaFact]
    public async Task AFailedCallHidesOnlyThisRow()
    {
        var recent = Album("Recent");
        foreach (var failAll in new[] { true, false })
        {
            var api = Api([recent, Album("Unplayed")], [recent]);
            var error = new CoralApiException(new ApiError { Error = "Something went wrong." }, HttpStatusCode.InternalServerError);
            if (failAll) api.AllAlbums(Arg.Any<CancellationToken>()).ThrowsAsync(error);
            else api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).ThrowsAsync(error);
            var ui = await ViewShell.Create(api, name: "not-played");

            var home = await Home(ui.Shell);

            Assert.Null(home.Error);
            Assert.Null(Names(home));
            Assert.Contains(home.Sections, s => s.Title == "Recently added");
        }
    }

    /// <summary>
    /// Offline, the real client answers the rows' calls from its cache. With no cached answer for the row's two calls (the first offline
    /// start after the update), Home still draws its other rows; with them cached, the row shows from the cache.
    /// </summary>
    [AvaloniaFact]
    public async Task OfflineFromTheCache()
    {
        var recent = Album("Recent");
        var unplayed = Album("Unplayed");
        foreach (var rowCached in new[] { false, true })
        {
            var handler = new Server(new()
            {
                ["/api/albums/recently-added"] = Json(new[] { recent }),
                ["/api/history/albums/most-played"] = "[]",
                ["/api/history/recommendations/albums"] = "[]",
                ["/api/playlists"] = "[]",
                ["/api/Auth/me"] = Json(new UserDto { Id = Guid.NewGuid(), Username = "tester", Role = UserRole.User, HasPassword = true }),
                ["/api/recommendations/excluded-tracks"] = "[]",
                ["/api/albums/all"] = Json(new[] { recent, unplayed }),
                ["/api/history/recent"] = "[]",
            });
            var cache = Path.Combine(TestTemp.Root, "coral-not-played-cache", Guid.NewGuid().ToString("N"));
            var api = new CoralApi(new Uri("http://203.0.113.5:5036/"), new Tokens("token", null), _ => { }, () => { }, handler, cache);
            await api.RecentlyAddedAlbums();
            await api.MostPlayedAlbums(12);
            await api.AlbumRecommendations(12);
            await api.Playlists();
            if (rowCached)
            {
                await api.AllAlbums();
                await api.RecentlyPlayed(100);
            }
            var ui = await ViewShell.Create(api, name: "not-played-offline");
            handler.Down = true;

            var home = await Home(ui.Shell);

            Assert.Null(home.Error);
            Assert.Equal(["Recent"], home.Sections.First(s => s.Title == "Recently added").Cards.Select(c => c.Title));
            Assert.Equal(rowCached ? ["Unplayed"] : null, Names(home));
        }
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, CoralApi.Json);

    private sealed class Server(Dictionary<string, string> answers) : HttpMessageHandler
    {
        public bool Down { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            // api/Auth/me is never cached, so Home needs the server for it (on main too). It keeps answering here, so
            // the test checks the rows' cached answers.
            if (Down && request.RequestUri!.AbsolutePath != "/api/Auth/me") throw new HttpRequestException("Connection refused");
            return Task.FromResult(answers.TryGetValue(request.RequestUri!.AbsolutePath, out var body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json") }
                : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }
}
