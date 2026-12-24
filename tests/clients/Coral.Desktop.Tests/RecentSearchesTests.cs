using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Recent searches on the empty Search page: what adds, the order, the limit, removing, and who sees the list.</summary>
[Collection(nameof(Snapshots))]
public class RecentSearchesTests
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-recent", Guid.NewGuid().ToString("N"));

    private PreferencesStore Prefs() => new(Path.Combine(_root, "prefs"));

    private async Task<ShellViewModel> Shell(ICoralApi api, string user = "ana", DownloadStore? downloads = null)
    {
        var shell = (await ViewShell.Create(api, name: "recent", preferences: Prefs(), downloads: downloads)).Shell;
        shell.Username = user;
        return shell;
    }

    private static SimpleAlbumDto Album(string name) =>
        new() { Id = Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false };

    private static SimpleArtistDto Artist(string name) => new() { Id = Guid.NewGuid(), Name = name, Favorited = false };

    private static void Results(ICoralApi api, SimpleAlbumDto[]? albums = null, SimpleArtistDto[]? artists = null, SimpleTrackDto[]? tracks = null,
        SearchTopResult? top = null) =>
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            TopResult = top,
            Albums = albums ?? [],
            Artists = artists ?? [],
            Tracks = (tracks ?? []).Select(Full).ToList(),
            TotalAlbums = 0, TotalArtists = 0, TotalTracks = 0,
        }));

    private static TrackDto Full(SimpleTrackDto t) => new()
    {
        Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [],
        Favorited = false, Format = t.Format, Album = new SimpleAlbumDto { Id = t.Album.Id, Name = t.Album.Name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false },
    };

    /// <summary>A Search page with results for "q".</summary>
    private static async Task<SearchPageViewModel> Search(ShellViewModel shell)
    {
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => !page.IsLoading);
        page.Query = "q";
        await Until(() => page.ShowPills && (page.Albums.Count > 0 || page.Artists.Count > 0 || page.Tracks.Count > 0 || page.Top is not null));
        return page;
    }

    private static async Task Until(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(20);
        }
    }

    private static List<string> Titles(ShellViewModel shell) => shell.RecentSearches.Items.Select(i => i.Title).ToList();

    [AvaloniaFact]
    public async Task OpeningFromResultsAddsNewestFirst()
    {
        var api = Make.Api();
        var album = Album("Album A");
        var artist = Artist("Artist B");
        var track = Make.Track("Track C", album.Id, "Singer");
        Results(api, [album], [artist], [track]);
        var shell = await Shell(api);
        var page = await Search(shell);

        page.Albums[0].OpenCommand.Execute(null);
        page.Artists[0].OpenCommand.Execute(null);
        page.Tracks[0].PlayCommand.Execute(null);

        Assert.Equal(["Track C", "Artist B", "Album A"], Titles(shell));
        Assert.Equal(["Track · Singer", "Artist", "Album"], shell.RecentSearches.Items.Select(i => i.Subtitle));
        Assert.Equal(track.Id, shell.RecentSearches.Items[0].Track?.Id);
        // The typed text is never kept.
        Assert.DoesNotContain("q", Titles(shell));
    }

    [AvaloniaFact]
    public async Task TopResultTrackPlaysAloneAndAddsTheTrack()
    {
        var api = Make.Api();
        var track = Make.Track("Song", Guid.NewGuid());
        Results(api, tracks: [Make.Track("Other")], top: new SearchTopResult { Kind = SearchResultKind.Track, Track = Full(track) });
        var shell = await Shell(api);
        var page = await Search(shell);
        page.OpenTopCommand.Execute(null);

        Assert.Same(page, shell.CurrentPage);
        Assert.Equal(track.Id, shell.Player.Current?.Track.Id);
        Assert.Equal(track.Id, Assert.Single(shell.Player.Queue).Track.Id);
        Assert.Equal(new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, "q"), shell.Player.Context);
        var item = Assert.Single(shell.RecentSearches.Items);
        Assert.Equal(RecentSearchKind.Track, item.Kind);
        Assert.Equal(track.Id, item.Id);
        Assert.Equal(track.Id, item.Track?.Id);
    }

    [AvaloniaFact]
    public async Task TopResultAlbumOpensItsPage()
    {
        var api = Make.Api();
        var album = Album("Album A");
        Results(api, top: new SearchTopResult { Kind = SearchResultKind.Album, Album = album });
        var shell = await Shell(api);
        var page = await Search(shell);
        page.OpenTopCommand.Execute(null);

        Assert.Equal(album.Id, Assert.IsType<AlbumPageViewModel>(shell.CurrentPage).Id);
        Assert.Null(shell.Player.Current);
        var item = Assert.Single(shell.RecentSearches.Items);
        Assert.Equal(RecentSearchKind.Album, item.Kind);
        Assert.Equal(album.Id, item.Id);
    }

    [AvaloniaFact]
    public async Task TopResultArtistOpensItsPage()
    {
        var api = Make.Api();
        var artist = Artist("Artist B");
        Results(api, top: new SearchTopResult { Kind = SearchResultKind.Artist, Artist = artist });
        var shell = await Shell(api);
        var page = await Search(shell);
        page.OpenTopCommand.Execute(null);

        Assert.IsType<ArtistPageViewModel>(shell.CurrentPage);
        Assert.Null(shell.Player.Current);
        var item = Assert.Single(shell.RecentSearches.Items);
        Assert.Equal(RecentSearchKind.Artist, item.Kind);
        Assert.Equal(artist.Id, item.Id);
    }

    [AvaloniaFact]
    public async Task OfflineATopResultTrackWithNothingDownloadedSaysSo()
    {
        var api = Make.Api();
        var root = Path.Combine(_root, "dl");
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
        var track = Make.Track("Far", Guid.NewGuid());
        Results(api, top: new SearchTopResult { Kind = SearchResultKind.Track, Track = Full(track) });
        var shell = await Shell(api, downloads: store);
        var page = await Search(shell);
        shell.Offline = true;
        page.OpenTopCommand.Execute(null);

        Assert.Null(shell.Player.Current);
        Assert.Equal("Far", shell.Toast?.Text);
        Assert.Same(page, shell.CurrentPage);
        Assert.Empty(shell.RecentSearches.Items);
    }

    [AvaloniaFact]
    public async Task ATopResultTrackOnAComputerThatCantPlayActsAsARow()
    {
        var api = Make.Api();
        var track = Make.Track("Song", Guid.NewGuid());
        var row = Make.Track("Row");
        Results(api, tracks: [row], top: new SearchTopResult { Kind = SearchResultKind.Track, Track = Full(track) });
        var shell = await Shell(api);
        var page = await Search(shell);
        var blocked = 0;
        shell.Player.CantPlayHere = () => blocked++;
        shell.Player.CanPlayHere = false;

        page.Tracks[0].PlayCommand.Execute(null);
        page.OpenTopCommand.Execute(null);

        Assert.Equal(2, blocked);
        Assert.Null(shell.Player.Current);
        var play = shell.Player.Attempted!.Single(c => c.Kind == PlaybackCommandKind.PlayTracks);
        Assert.Equal([track.Id], play.TrackIds);
        // Both were played from search, so both are recent, as a row is.
        Assert.Equal(["Song", "Row"], Titles(shell));
    }

    [AvaloniaFact]
    public async Task TheTopResultSaysWhatItIs()
    {
        var api = Make.Api();
        Results(api, top: new SearchTopResult { Kind = SearchResultKind.Track, Track = Full(Make.Track("Song", Guid.NewGuid())) });
        var shell = await Shell(api);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        try
        {
            var page = await Search(shell);
            Dispatcher.UIThread.RunJobs();
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Command == page.OpenTopCommand);
            Assert.Equal("Top result: Song, Track", AutomationProperties.GetName(button));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task MenuActionsAddNothing()
    {
        var api = Make.Api();
        var album = Album("Album A");
        var track = Make.Track("Track C", album.Id, "Singer");
        Results(api, [album], [Artist("Artist B")], [track]);
        var shell = await Shell(api);
        var page = await Search(shell);

        void Pick(object source, string label) => shell.MenuFor(source)!.Single(e => e.Label == label).Pick!();
        Pick(page.Tracks[0], "Play next");
        Pick(page.Tracks[0], "Add to queue");
        Pick(page.Albums[0], "Add to queue");
        Pick(page.Artists[0], "Play next");
        Pick(page.Tracks[0], "Go to album");
        Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(shell.RecentSearches.Items);
    }

    [AvaloniaFact]
    public async Task ARecentAlbumKeepsItsMenuAfterARestart()
    {
        var album = Album("With artist") with { Artists = [new SimpleArtistDto { Id = Guid.NewGuid(), Name = "Band", Favorited = false }] };
        var shell = await Shell(Make.Api());
        shell.RecentSearches.Add(RecentSearches.Album(album));

        var again = await Shell(Make.Api());
        var page = new SearchPageViewModel(again);
        again.Navigate(page);
        await Until(() => page.Recent.Count == 1);
        var target = Assert.IsType<AlbumTarget>(page.Recent[0].Target);
        Assert.Equal("Band", Assert.Single(target.Artists).Name);
        var menu = again.MenuFor(target)!;
        menu.Single(e => e.Label == "Go to artist").Pick!();
        Assert.Equal("Band", Assert.IsType<ArtistPageViewModel>(again.CurrentPage).Name);
    }

    [AvaloniaFact]
    public async Task OpeningAgainMovesToTheTop()
    {
        var api = Make.Api();
        var a = Album("First");
        var b = Album("Second");
        Results(api, [a, b]);
        var shell = await Shell(api);
        var page = await Search(shell);
        page.Albums[0].OpenCommand.Execute(null);
        page.Albums[1].OpenCommand.Execute(null);
        Assert.Equal(["Second", "First"], Titles(shell));
        page.Albums[0].OpenCommand.Execute(null);
        Assert.Equal(["First", "Second"], Titles(shell));
    }

    [AvaloniaFact]
    public async Task KeepsTenAtMost()
    {
        var api = Make.Api();
        var albums = Enumerable.Range(1, 12).Select(i => Album($"A{i}")).ToArray();
        Results(api, albums);
        var shell = await Shell(api);
        var page = await Search(shell);
        foreach (var card in page.Albums.ToList()) card.OpenCommand.Execute(null);
        Assert.Equal(10, shell.RecentSearches.Items.Count);
        Assert.Equal(Enumerable.Range(3, 10).Reverse().Select(i => $"A{i}"), Titles(shell));
    }

    [AvaloniaFact]
    public async Task RemoveOneAndClear()
    {
        var api = Make.Api();
        var shell = await Shell(api);
        foreach (var n in new[] { "One", "Two", "Three" }) shell.RecentSearches.Add(RecentSearches.Album(Album(n)));
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => page.Recent.Count == 3);
        Assert.True(page.ShowRecent);
        Assert.False(page.ShowPills);

        page.Recent.Single(r => r.Title == "Two").RemoveCommand.Execute(null);
        Assert.Equal(["Three", "One"], page.Recent.Select(r => r.Title));
        Assert.Equal(["Three", "One"], Titles(shell));

        page.ClearRecentCommand.Execute(null);
        Assert.Empty(page.Recent);
        Assert.Empty(shell.RecentSearches.Items);
        Assert.False(page.ShowRecent);
        Assert.True(page.ShowNoRecent);
        Assert.Empty(Prefs().Load().RecentSearches ?? new Dictionary<string, IReadOnlyList<RecentSearch>>());
    }

    [AvaloniaFact]
    public async Task KeptAfterARestartPerServerAndUser()
    {
        var api = Make.Api();
        var track = Make.Track("Kept", Guid.NewGuid());
        var shell = await Shell(api);
        shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), "Someone"));
        shell.RecentSearches.Add(RecentSearches.Track(track));

        // A restart: a new shell on the same prefs folder, same server and user.
        var again = await Shell(Make.Api());
        Assert.Equal(["Kept", "Someone"], Titles(again));
        Assert.Equal(track.Id, again.RecentSearches.Items[0].Track?.Id);
        Assert.Equal(RecentSearchKind.Artist, again.RecentSearches.Items[1].Kind);

        // Another user on the same server, and the same user on another server, start empty.
        var other = await Shell(Make.Api(), user: "bo");
        Assert.Empty(other.RecentSearches.Items);
        var page = new SearchPageViewModel(other);
        other.Navigate(page);
        await Until(() => !page.IsLoading);
        Assert.Empty(page.Recent);
        Assert.True(page.ShowNoRecent);
        var elsewhere = Make.Api();
        elsewhere.Base.Returns(new Uri("http://198.51.100.7:5036/"));
        Assert.Empty((await Shell(elsewhere)).RecentSearches.Items);

        // Signed out: nothing shows, and the list stays for the next sign-in.
        again.SignOut();
        Assert.Empty(again.RecentSearches.Items);
        Assert.Equal(["Kept", "Someone"], Titles(await Shell(Make.Api())));
    }

    /// <summary>
    /// A prefs.json from before albums had genres (task 510): it still loads, with all the settings. A required genres
    /// field made the whole file fail to read, so the next save would have lost them.
    /// </summary>
    [Fact]
    public void APrefsFileFromBeforeGenres_StillLoads()
    {
        var album = Album("Saved");
        Prefs().Save(new Preferences(Server: "http://192.0.2.4:5031/", DownloadLocation: "/music/coral", Library: LibraryChoice.Server,
            RecentSearches: new Dictionary<string, IReadOnlyList<RecentSearch>> { ["ana"] = [RecentSearches.Album(album)] }));
        // As the app before the update wrote it: an album without genres, label or catalogue number
        var path = Path.Combine(_root, "prefs", "prefs.json");
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        var saved = json["recentSearches"]!["ana"]![0]!["album"]!.AsObject();
        foreach (var name in new[] { "genres", "label", "catalogNumber" }) saved.Remove(name);
        File.WriteAllText(path, json.ToJsonString());
        Assert.DoesNotContain("genres", File.ReadAllText(path));

        var loaded = Prefs().Load();

        Assert.Equal("http://192.0.2.4:5031/", loaded.Server);
        Assert.Equal("/music/coral", loaded.DownloadLocation);
        Assert.Equal(LibraryChoice.Server, loaded.Library);
        var recent = Assert.Single(loaded.RecentSearches!["ana"]);
        Assert.Equal(album.Id, recent.Album?.Id);
        Assert.Null(recent.Album?.Genres);
    }

    [AvaloniaFact]
    public async Task ARecentArtistOrAlbumOpensAndATrackPlays()
    {
        var api = Make.Api();
        var shell = await Shell(api);
        var artistId = Guid.NewGuid();
        var album = Album("Opened");
        var track = Make.Track("Played", Guid.NewGuid());
        shell.RecentSearches.Add(RecentSearches.Artist(artistId, "Band"));
        shell.RecentSearches.Add(RecentSearches.Album(album));
        shell.RecentSearches.Add(RecentSearches.Track(track));
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => page.Recent.Count == 3);

        page.Recent.Single(r => r.Title == "Played").OpenCommand.Execute(null);
        await Until(() => shell.Player.Current?.Track.Id == track.Id);
        Assert.Same(page, shell.CurrentPage);

        page.Recent.Single(r => r.Title == "Band").OpenCommand.Execute(null);
        Assert.Equal(artistId, Assert.IsType<ArtistPageViewModel>(shell.CurrentPage).Id);
        // Opening it again moved it to the top.
        Assert.Equal(["Band", "Played", "Opened"], Titles(shell));

        shell.GoBackCommand.Execute(null);
        Assert.Same(page, shell.CurrentPage);
        Assert.Equal(["Band", "Played", "Opened"], page.Recent.Select(r => r.Title));
        page.Recent.Single(r => r.Title == "Opened").OpenCommand.Execute(null);
        Assert.Equal(album.Id, Assert.IsType<AlbumPageViewModel>(shell.CurrentPage).Id);
    }

    [AvaloniaFact]
    public async Task AMissingItemKeepsThePageWhole()
    {
        var api = Make.Api();
        var gone = Album("Gone");
        api.Album(gone.Id, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "Album not found" }, HttpStatusCode.NotFound));
        var shell = await Shell(api);
        shell.RecentSearches.Add(RecentSearches.Album(gone));
        shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), "Here"));
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => !page.IsLoading);
        Assert.Null(page.Error);
        Assert.Equal(["Here", "Gone"], page.Recent.Select(r => r.Title));

        page.Recent.Single(r => r.Title == "Gone").OpenCommand.Execute(null);
        var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
        await Until(() => album.Error is not null);
        Assert.Equal("Album not found", album.Error);
        // Back on Search, the list still draws.
        shell.GoBackCommand.Execute(null);
        Assert.Equal(2, page.Recent.Count);
    }

    [AvaloniaFact]
    public async Task OfflineATrackWithNothingDownloadedSaysSo()
    {
        var api = Make.Api();
        var root = Path.Combine(_root, "dl");
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
        var shell = await Shell(api, downloads: store);
        var track = Make.Track("Far", Guid.NewGuid());
        shell.RecentSearches.Add(RecentSearches.Track(track));
        shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), "Top"));
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => page.Recent.Count == 2);
        shell.Offline = true;
        page.Recent.Single(r => r.Title == "Far").OpenCommand.Execute(null);
        Assert.Null(shell.Player.Current);
        Assert.Equal("Far", shell.Toast?.Text);
        // Not played, so not moved.
        Assert.Equal(["Top", "Far"], Titles(shell));
    }

    [AvaloniaFact]
    public async Task TypingHidesTheListAndClearingShowsIt()
    {
        var api = Make.Api();
        Results(api, [Album("Found")]);
        var shell = await Shell(api);
        shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), "Remembered"));
        var page = new SearchPageViewModel(shell);
        shell.Navigate(page);
        await Until(() => page.ShowRecent);
        page.Query = "f";
        Assert.False(page.ShowRecent);
        Assert.True(page.ShowPills);
        page.Query = "";
        await Until(() => page.ShowRecent);
        Assert.False(page.ShowPills);
    }

    // MARK: Rendered

    private static List<Button> Rows(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent")).ToList();

    private static async Task Settle()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }

    [AvaloniaFact]
    public async Task TheKeyboardReachesTheRows()
    {
        var api = Make.Api();
        var ui = await ViewShell.Create(api, name: "recent-keys", preferences: Prefs());
        var shell = ui.Shell;
        shell.Username = "ana";
        foreach (var n in new[] { "C", "B", "A" }) shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), n));
        shell.GoHomeCommand.Execute(null);
        var window = ui.Window();
        try
        {
            await Settle();
            var field = window.FindControl<TextBox>("Search")!;
            field.Focus();
            // Down in the empty field opens Search and goes on to the first row.
            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            await Settle();
            Assert.IsType<SearchPageViewModel>(shell.CurrentPage);
            Assert.True(Rows(window)[0].IsFocused);

            window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
            await Settle();
            Assert.True(Rows(window)[1].IsFocused);
            Assert.True(Rows(window)[1].GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("remove")).IsVisible);

            // Delete removes the focused row; focus takes the row now in its place.
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            await Settle();
            Assert.Equal(["A", "C"], Titles(shell));
            Assert.True(Rows(window)[1].IsFocused);

            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            await Settle();
            Assert.True(field.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task HoverShowsTheRemoveButton()
    {
        var ui = await ViewShell.Create(Make.Api(), name: "recent-hover", preferences: Prefs());
        var shell = ui.Shell;
        shell.Username = "ana";
        foreach (var n in new[] { "B", "A" }) shell.RecentSearches.Add(RecentSearches.Artist(Guid.NewGuid(), n));
        var window = ui.Window();
        try
        {
            shell.Navigate(new SearchPageViewModel(shell));
            await Settle();
            Button Remove(Button row) => row.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("remove"));
            var rows = Rows(window);
            Assert.All(rows, r => Assert.False(Remove(r).IsVisible));

            var at = rows[1].TranslatePoint(new Point(rows[1].Bounds.Width / 2, rows[1].Bounds.Height / 2), window)!.Value;
            window.MouseMove(at);
            await Settle();
            Assert.False(Remove(rows[0]).IsVisible);
            Assert.True(Remove(rows[1]).IsVisible);

            // Clicking the × removes that row only; the row itself doesn't open.
            var x = Remove(rows[1]);
            var on = x.TranslatePoint(new Point(x.Bounds.Width / 2, x.Bounds.Height / 2), window)!.Value;
            window.MouseMove(on);
            window.MouseDown(on, MouseButton.Left);
            window.MouseUp(on, MouseButton.Left);
            await Settle();
            Assert.Equal(["A"], Titles(shell));
            Assert.IsType<SearchPageViewModel>(shell.CurrentPage);

            window.MouseMove(new Point(2, 2));
            await Settle();
            Assert.False(Remove(Rows(window).Single()).IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AClickInTheEmptyFieldOpensSearchAndTabDoesNot()
    {
        var ui = await ViewShell.Create(Make.Api(), name: "recent-click", preferences: Prefs());
        var shell = ui.Shell;
        shell.Username = "ana";
        shell.GoHomeCommand.Execute(null);
        var window = ui.Window();
        try
        {
            await Settle();
            var field = window.FindControl<TextBox>("Search")!;
            field.Focus(NavigationMethod.Tab);
            await Settle();
            Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            var at = field.TranslatePoint(new Avalonia.Point(20, field.Bounds.Height / 2), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            await Settle();
            var page = Assert.IsType<SearchPageViewModel>(shell.CurrentPage);
            Assert.True(page.ShowNoRecent);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OfflineRowsWithNothingDownloadedAreGreyed()
    {
        var api = Make.Api();
        var root = Path.Combine(_root, "dl");
        var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
        var ui = await ViewShell.Create(api, name: "recent-offline", preferences: Prefs(), downloads: store);
        var shell = ui.Shell;
        shell.Username = "ana";
        shell.RecentSearches.Add(RecentSearches.Album(Album("Far")));
        var window = ui.Window();
        try
        {
            shell.Navigate(new SearchPageViewModel(shell));
            await Settle();
            Assert.Equal(1.0, Rows(window).Single().Opacity);
            shell.Offline = true;
            await Settle();
            Assert.Equal(0.4, Rows(window).Single().Opacity);
        }
        finally
        {
            window.Close();
        }
    }
}
