using System.Collections.Concurrent;
using Avalonia;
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

namespace Coral.Desktop.Tests;

/// <summary>
/// Quick search (Ctrl+K / ⌘K) on the fake API, in a real window: the keys, picking each kind, a late answer, Enter
/// before the answer, recent searches, offline, a computer that can't play, focus going back, and the mouse.
/// </summary>
[Collection(nameof(Snapshots))]
public class QuickSearchTests
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-quick", Guid.NewGuid().ToString("N"));
    private readonly ICoralApi _api = Make.Api();
    private readonly FakeEngine _engine = new();
    /// <summary>Answers per search text; a text with no entry answers <see cref="_default"/> at once.</summary>
    private readonly ConcurrentDictionary<string, TaskCompletionSource<SearchResult>> _held = new();
    private SearchResult _default = Empty;

    private static readonly SearchResult Empty = new() { Albums = [], Artists = [], Tracks = [], TotalAlbums = 0, TotalArtists = 0, TotalTracks = 0 };

    public QuickSearchTests()
    {
        _api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(ci => _held.TryGetValue(ci.ArgAt<string>(0), out var held) ? held.Task : Task.FromResult(_default));
    }

    private sealed record Ui(ShellViewModel Shell, MainWindow Window);

    private async Task<Ui> Open(DownloadStore? downloads = null)
    {
        var ui = await ViewShell.Create(_api, _engine, name: "quick", preferences: new PreferencesStore(Path.Combine(_root, "prefs")), downloads: downloads);
        ui.Shell.Username = "ana";
        // A page that needs nothing from the server, to check that it stays.
        ui.Shell.Navigate(new QueuePageViewModel(ui.Shell));
        var window = ui.Window();
        await Settle();
        return new Ui(ui.Shell, window);
    }

    private static SimpleAlbumDto Album(string name, Guid? id = null) =>
        new() { Id = id ?? Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false };

    private static SimpleArtistDto Artist(string name) => new() { Id = Guid.NewGuid(), Name = name, Favorited = false };

    private static TrackDto Full(SimpleTrackDto t) => new()
    {
        Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [],
        Favorited = false, Format = t.Format, Key = t.Key, Bpm = t.Bpm, BpmSource = t.BpmSource,
        Album = new SimpleAlbumDto { Id = t.Album.Id, Name = t.Album.Name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false },
    };

    private static SearchResult Result(SearchTopResult? top = null, SimpleTrackDto[]? tracks = null, SimpleAlbumDto[]? albums = null, SimpleArtistDto[]? artists = null) => new()
    {
        TopResult = top,
        Tracks = (tracks ?? []).Select(Full).ToList(),
        Albums = albums ?? [],
        Artists = artists ?? [],
        TotalAlbums = 0, TotalArtists = 0, TotalTracks = 0,
    };

    private TaskCompletionSource<SearchResult> Hold(string q)
    {
        var tcs = new TaskCompletionSource<SearchResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _held[q] = tcs;
        return tcs;
    }

    private static QuickSearchViewModel Panel(ShellViewModel shell) => Assert.IsType<QuickSearchViewModel>(shell.Modal);

    private static void CtrlK(Window window) => window.KeyPressQwerty(PhysicalKey.K, ShellViewModel.QuickSearchModifier == KeyModifiers.Meta ? RawInputModifiers.Meta : RawInputModifiers.Control);

    private static void Press(Window window, PhysicalKey key) => window.KeyPressQwerty(key, RawInputModifiers.None);

    private static TextBox Field(Window window) => window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "Field");

    private static List<Button> RowButtons(Window window) =>
        window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("quickRow") && b.IsEffectivelyVisible).ToList();

    /// <summary>Opens the panel with Ctrl+K and types <paramref name="text"/>, then waits for its rows.</summary>
    private static async Task<QuickSearchViewModel> Type(Ui ui, string text, bool wait = true)
    {
        if (ui.Shell.Modal is not QuickSearchViewModel) CtrlK(ui.Window);
        await Settle();
        var panel = Panel(ui.Shell);
        ui.Window.KeyTextInput(text);
        if (wait) await Until(() => !panel.Loading && (panel.ShownFor == text.Trim() || panel.ShowError));
        return panel;
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }

    private static async Task Until(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(20);
        }
    }

    [AvaloniaFact]
    public async Task TracksShowKeyAndBpmWhenTheyAreOn()
    {
        var track = Make.Track("Low Tide") with
        {
            Key = new TrackKeyDto { Camelot = "8A", Name = "A minor", Source = MusicalKeySource.Tag }, Bpm = 174.2, BpmSource = BpmSource.Tag,
        };
        _default = Result(tracks: [track, Make.Track("Low Sun")], albums: [Album("Low Tide")]);
        var ui = await Open();
        try
        {
            await Type(ui, "low");
            await Settle();
            Assert.Empty(Cells());

            ui.Shell.TrackInfo.ShowKey = true;
            ui.Shell.TrackInfo.ShowBpm = true;
            await Settle();
            // A track without them keeps empty cells; the album has none
            Assert.Equal(["8A", "174 BPM", "", ""], Cells().Select(c => c.Text ?? ""));
            // The selection's "Play" doesn't move them
            double[] Places() => Cells().Select(c => c.TranslatePoint(default, ui.Window)!.Value.X).ToArray();
            var before = Places();
            Press(ui.Window, PhysicalKey.ArrowDown);
            await Settle();
            Assert.Equal(before, Places());
        }
        finally
        {
            ui.Window.Close();
        }

        List<TextBlock> Cells() => ui.Window.GetVisualDescendants().OfType<TrackCells>()
            .SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()).Where(t => t.IsEffectivelyVisible).ToList();
    }

    // MARK: Keys

    [AvaloniaFact]
    public async Task CtrlKOpensAndClosesAndEscCloses()
    {
        var ui = await Open();
        try
        {
            CtrlK(ui.Window);
            await Settle();
            var panel = Panel(ui.Shell);
            Assert.True(Field(ui.Window).IsFocused);
            Assert.Equal("", panel.Query);

            CtrlK(ui.Window);
            await Settle();
            Assert.Null(ui.Shell.Modal);

            CtrlK(ui.Window);
            await Settle();
            Assert.IsType<QuickSearchViewModel>(ui.Shell.Modal);
            Press(ui.Window, PhysicalKey.Escape);
            await Settle();
            Assert.Null(ui.Shell.Modal);
            Assert.IsType<QueuePageViewModel>(ui.Shell.CurrentPage);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OpensFromTheSidebarFieldAndGivesFocusBack()
    {
        var ui = await Open();
        try
        {
            var sidebar = ui.Window.FindControl<TextBox>("Search")!;
            sidebar.Focus();
            await Settle();
            var panel = await Type(ui, "song", wait: false);
            await Settle();
            Assert.Equal("song", panel.Query);
            // The sidebar's text and the page don't change.
            Assert.Equal("", ui.Shell.SearchText);
            Assert.IsType<QueuePageViewModel>(ui.Shell.CurrentPage);
            Press(ui.Window, PhysicalKey.Escape);
            await Settle();
            Assert.True(sidebar.IsFocused);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FocusGoesBackToAButton()
    {
        var ui = await Open();
        try
        {
            var nav = ui.Window.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("nav") && b.IsEffectivelyVisible);
            nav.Focus(NavigationMethod.Tab);
            await Settle();
            CtrlK(ui.Window);
            await Settle();
            Assert.True(Field(ui.Window).IsFocused);
            CtrlK(ui.Window);
            await Settle();
            Assert.True(nav.IsFocused);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task NotOverADialogAMenuSetupOrSignedOut()
    {
        var ui = await Open();
        try
        {
            var dialog = new ConfirmDialog("Delete?", "Body", "Delete", () => Task.CompletedTask);
            ui.Shell.Modal = dialog;
            CtrlK(ui.Window);
            await Settle();
            Assert.Same(dialog, ui.Shell.Modal);
            ui.Shell.Modal = null;

            Assert.False(ui.Shell.HandleKey(Key.K, ShellViewModel.QuickSearchModifier, textBoxFocused: false, menuOpen: true));
            Assert.Null(ui.Shell.Modal);

            // First-run setup over a signed-in shell ("Add your music").
            ui.Shell.Setup = new SetupViewModel(ui.Shell, new Uri("http://127.0.0.1:5036/"), "127.0.0.1");
            Assert.False(ui.Shell.HandleKey(Key.K, ShellViewModel.QuickSearchModifier, textBoxFocused: false));
            Assert.Null(ui.Shell.Modal);
            ui.Shell.Setup = null;

            // Other modifiers do nothing.
            Assert.False(ui.Shell.HandleKey(Key.K, KeyModifiers.Control | KeyModifiers.Shift, textBoxFocused: false));
            Assert.False(ui.Shell.HandleKey(Key.K, KeyModifiers.None, textBoxFocused: false));

            ui.Shell.Api = null;
            Assert.False(ui.Shell.HandleKey(Key.K, ShellViewModel.QuickSearchModifier, textBoxFocused: false));
            Assert.Null(ui.Shell.Modal);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task CommandKOnMacControlKElsewhere()
    {
        try
        {
            Chrome.ForceMac = true;
            Assert.Equal(KeyModifiers.Meta, ShellViewModel.QuickSearchModifier);
            var ui = await Open();
            try
            {
                Assert.False(ui.Shell.HandleKey(Key.K, KeyModifiers.Control, textBoxFocused: false));
                Assert.Null(ui.Shell.Modal);
                Assert.Equal("⌘K", ui.Window.FindControl<TextBlock>("SearchHint")!.Text);
                ui.Window.KeyPressQwerty(PhysicalKey.K, RawInputModifiers.Meta);
                await Settle();
                Assert.IsType<QuickSearchViewModel>(ui.Shell.Modal);
            }
            finally
            {
                ui.Window.Close();
            }
        }
        finally
        {
            Chrome.ForceMac = false;
        }
        Assert.Equal(KeyModifiers.Control, ShellViewModel.QuickSearchModifier);
    }

    [AvaloniaFact]
    public async Task SpaceTypesASpaceAndTheMusicGoesOn()
    {
        var ui = await Open();
        try
        {
            ui.Shell.Player.Play([new QueueItem(Make.Track("A"), null)]);
            ui.Shell.Player.Handle(new EngineEvent.FileLoaded());
            ui.Shell.Player.Handle(new EngineEvent.Idle(false));
            _engine.Calls.Clear();
            var panel = await Type(ui, "a", wait: false);
            Press(ui.Window, PhysicalKey.Space);
            ui.Window.KeyTextInput(" ");
            ui.Window.KeyTextInput("b");
            await Settle();
            Assert.Equal("a b", panel.Query);
            Assert.DoesNotContain("pause", _engine.Calls);
            Assert.False(ui.Shell.Player.Paused);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    // MARK: Picking

    [AvaloniaFact]
    public async Task EnterOnATrackPlaysItAloneAndThePageStays()
    {
        var track = Make.Track("Song", Guid.NewGuid());
        _default = Result(new SearchTopResult { Kind = SearchResultKind.Track, Track = Full(track) }, tracks: [Make.Track("Other")]);
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "song");
            Assert.Equal(["Top result", "Tracks"], panel.Groups.Select(g => g.Header));
            Assert.Equal("Track · Artist", panel.Rows[0].Subtitle);
            Assert.Equal("Artist · Album", panel.Rows[1].Subtitle);
            // Screen readers hear the title, the kind once, then the details.
            Assert.Equal("Song, Track, Artist", panel.Rows[0].Name);
            Assert.Equal("Other, Track, Artist · Album", panel.Rows[1].Name);
            Assert.Equal("Show all results", panel.Rows[^1].Name);
            Assert.Equal("Show all results", panel.Rows[^1].Title);
            Assert.Same(panel.Rows[0], panel.Selected);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();

            Assert.Null(ui.Shell.Modal);
            Assert.IsType<QueuePageViewModel>(ui.Shell.CurrentPage);
            Assert.Equal(track.Id, Assert.Single(ui.Shell.Player.Queue).Track.Id);
            Assert.Equal(new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, "song"), ui.Shell.Player.Context);
            Assert.Equal(track.Id, ui.Shell.RecentSearches.Items[0].Id);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task DownPicksAnAlbumAnArtistAndAPlaylist()
    {
        var album = Album("Kept");
        var artist = Artist("Singer");
        var playlistId = Guid.NewGuid();
        _api.Playlists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<PlaylistSummaryDto>>(
        [
            new PlaylistSummaryDto { Id = playlistId, Name = "Late KEPT mix", Description = "", TrackCount = 3, DurationInSeconds = 600, Artworks = [],
                CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now },
            new PlaylistSummaryDto { Id = Guid.NewGuid(), Name = "Other", Description = "", TrackCount = 1, DurationInSeconds = 60, Artworks = [],
                CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now },
        ]));
        _default = Result(tracks: [Make.Track("T")], albums: [album], artists: [artist]);
        var ui = await Open();
        try
        {
            await ui.Shell.LoadSidebar();
            var panel = await Type(ui, "kept");
            Assert.Equal(["Tracks", "Albums", "Artists", "Playlists"], panel.Groups.Select(g => g.Header));
            Assert.Equal("3 tracks", panel.Groups[3].Rows.Single().Subtitle);
            Assert.Equal("Late KEPT mix, Playlist, 3 tracks", panel.Groups[3].Rows.Single().Name);
            Assert.Equal("Kept, Album, 2020", panel.Groups[1].Rows.Single().Name);
            Assert.Equal("Singer, Artist", panel.Groups[2].Rows.Single().Name);

            // Down twice: the album (the first row is the track); Up stops at the top.
            Press(ui.Window, PhysicalKey.ArrowUp);
            Assert.Same(panel.Rows[0], panel.Selected);
            Press(ui.Window, PhysicalKey.ArrowDown);
            Assert.Equal("Open", panel.Selected!.Action);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(album.Id, Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage).Id);
            Assert.Null(ui.Shell.Player.Current);

            panel = await Type(ui, "kept");
            Press(ui.Window, PhysicalKey.ArrowDown);
            Press(ui.Window, PhysicalKey.ArrowDown);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(artist.Id, Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage).Id);

            panel = await Type(ui, "kept");
            for (var i = 0; i < 3; i++) Press(ui.Window, PhysicalKey.ArrowDown);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(playlistId, Assert.IsType<PlaylistPageViewModel>(ui.Shell.CurrentPage).Id);

            // Down past the end stops on Show all results, which opens Search with the text.
            panel = await Type(ui, "kept");
            for (var i = 0; i < 10; i++) Press(ui.Window, PhysicalKey.ArrowDown);
            Assert.Same(panel.ShowAll, panel.Selected);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal("kept", Assert.IsType<SearchPageViewModel>(ui.Shell.CurrentPage).Query);

            // Albums and artists are recent; playlists and Show all results are not.
            Assert.Equal([RecentSearchKind.Artist, RecentSearchKind.Album], ui.Shell.RecentSearches.Items.Select(i => i.Kind));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheMouseSelectsAndPicks()
    {
        var album = Album("Clicked");
        _default = Result(tracks: [Make.Track("T")], albums: [album]);
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "c");
            await Settle();
            var row = RowButtons(ui.Window).First(b => (b.DataContext as QuickRow)?.Title == "Clicked");
            var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), ui.Window)!.Value;
            ui.Window.MouseMove(at);
            await Settle();
            Assert.Equal("Clicked", panel.Selected?.Title);
            ui.Window.MouseDown(at, MouseButton.Left);
            ui.Window.MouseUp(at, MouseButton.Left);
            await Settle();
            Assert.Equal(album.Id, Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage).Id);
            Assert.Null(ui.Shell.Modal);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    /// <summary>The spinner is for an answer that takes long: after one that came in time it never starts.</summary>
    [AvaloniaFact]
    public async Task AnAnswerInTimeNeverShowsTheSpinner()
    {
        _default = Result(albums: [Album("Quick")]);
        var ui = await Open();
        try
        {
            CtrlK(ui.Window);
            await Settle();
            var panel = Panel(ui.Shell);
            var spun = false;
            panel.PropertyChanged += (_, e) => spun |= e.PropertyName == nameof(panel.Loading) && panel.Loading && panel.ShownFor == "q";
            ui.Window.KeyTextInput("q");
            await Until(() => panel.ShownFor == "q");
            // Past the moment the spinner would start, by the same clock.
            var after = Task.Delay(QuickSearchViewModel.SpinnerAfter + TimeSpan.FromMilliseconds(100));
            await Until(() => after.IsCompleted);
            Assert.False(spun);
            Assert.False(panel.Loading);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    // MARK: Late answers and Enter

    [AvaloniaFact]
    public async Task ALateAnswerForOlderTextNeverReplacesNewerRows()
    {
        var first = Hold("a");
        _default = Result(albums: [Album("Newer")]);
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "a", wait: false);
            await Task.Delay(250);
            await Settle();
            ui.Window.KeyTextInput("b");
            await Until(() => panel.HasGroups);
            Assert.Equal("Newer", panel.Rows[0].Title);

            first.SetResult(Result(albums: [Album("Older")]));
            await Task.Delay(100);
            await Settle();
            Assert.Equal("Newer", panel.Rows[0].Title);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OlderRowsStayWhileLoadingAndEnterWaitsForTheNewAnswer()
    {
        var older = Album("Older");
        var newer = Album("Newer");
        _held["ne"] = new TaskCompletionSource<SearchResult>();
        _held["ne"].SetResult(Result(albums: [older]));
        var held = Hold("new");
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "ne");
            ui.Window.KeyTextInput("w");
            await Until(() => panel.Loading);
            // The older rows stay; Enter waits.
            Assert.Equal("Older", panel.Rows[0].Title);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Same(panel, ui.Shell.Modal);
            Assert.True(panel.EnterWaiting);

            held.SetResult(Result(albums: [newer]));
            await Until(() => ui.Shell.Modal is null);
            Assert.Equal(newer.Id, Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage).Id);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TypingMovingOrClosingCancelsAWaitingEnter()
    {
        var held = Hold("x");
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "x", wait: false);
            Press(ui.Window, PhysicalKey.Enter);
            Assert.True(panel.EnterWaiting);
            Press(ui.Window, PhysicalKey.ArrowDown);
            Assert.False(panel.EnterWaiting);

            Press(ui.Window, PhysicalKey.Enter);
            Assert.True(panel.EnterWaiting);
            var later = Hold("xy");
            ui.Window.KeyTextInput("y");
            Assert.False(panel.EnterWaiting);
            later.SetResult(Result(albums: [Album("Y")]));
            await Until(() => panel.HasGroups);
            Assert.Same(panel, ui.Shell.Modal);
            Assert.IsType<QueuePageViewModel>(ui.Shell.CurrentPage);

            // Closing drops it too: an answer after Esc opens nothing.
            var last = Hold("xyz");
            ui.Window.KeyTextInput("z");
            Press(ui.Window, PhysicalKey.Enter);
            Assert.True(panel.EnterWaiting);
            Press(ui.Window, PhysicalKey.Escape);
            await Settle();
            Assert.Null(ui.Shell.Modal);
            last.SetResult(Result(albums: [Album("Z")]));
            held.SetResult(Result(albums: [Album("X")]));
            await Task.Delay(300);
            await Settle();
            Assert.IsType<QueuePageViewModel>(ui.Shell.CurrentPage);
            Assert.Null(ui.Shell.Modal);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    // MARK: States

    [AvaloniaFact]
    public async Task NoResultsAndErrorPickNothing()
    {
        var ui = await Open();
        try
        {
            var panel = await Type(ui, "zz");
            Assert.True(panel.ShowNoResults);
            Assert.Equal("No results for “zz”", panel.NoResultsTitle);
            Assert.False(panel.ShowShowAll);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Same(panel, ui.Shell.Modal);

            var calls = 0;
            _api.Search("zzz", Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => ++calls == 1
                    ? Task.FromException<SearchResult>(new CoralApiException(new ApiError { Error = "Server says no." }))
                    : Task.FromResult(Result(albums: [Album("Back")])));
            ui.Window.KeyTextInput("z");
            await Until(() => panel.ShowError);
            Assert.Equal("Server says no.", panel.Error);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Same(panel, ui.Shell.Modal);
            Assert.False(panel.EnterWaiting);

            panel.TryAgainCommand.Execute(null);
            await Until(() => panel.HasGroups);
            Assert.Equal("Back", panel.Rows[0].Title);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    // MARK: Recent searches

    [AvaloniaFact]
    public async Task PicksAreRecentAndTheEmptyPanelShowsThem()
    {
        var album = Album("Remembered");
        var track = Make.Track("Heard", album.Id);
        _default = Result(new SearchTopResult { Kind = SearchResultKind.Album, Album = album }, tracks: [track]);
        var ui = await Open();
        try
        {
            await Type(ui, "re");
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            await Type(ui, "re");
            Press(ui.Window, PhysicalKey.ArrowDown);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(["Heard", "Remembered"], ui.Shell.RecentSearches.Items.Select(i => i.Title));

            CtrlK(ui.Window);
            await Settle();
            var panel = Panel(ui.Shell);
            Assert.Equal("Recent searches", Assert.Single(panel.Groups).Header);
            Assert.Equal(["Heard", "Remembered"], panel.Rows.Select(r => r.Title));
            Assert.False(panel.ShowShowAll);
            Press(ui.Window, PhysicalKey.ArrowDown);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(album.Id, Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage).Id);
            Assert.Equal(["Remembered", "Heard"], ui.Shell.RecentSearches.Items.Select(i => i.Title));

            // Clearing the text brings them back.
            panel = await Type(ui, "re");
            Assert.NotEqual("Recent searches", panel.Groups[0].Header);
            Press(ui.Window, PhysicalKey.Backspace);
            Press(ui.Window, PhysicalKey.Backspace);
            await Settle();
            Assert.Equal("", panel.Query);
            Assert.Equal("Recent searches", panel.Groups[0].Header);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task AnOpenSearchPageShowsTheNewRecentList()
    {
        var album = Album("Fresh");
        _default = Result(albums: [album]);
        var ui = await Open();
        try
        {
            var page = new SearchPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            await Settle();
            await Type(ui, "f");
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal("Fresh", Assert.Single(page.Recent).Title);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    // MARK: Offline and no audio

    [AvaloniaFact]
    public async Task OfflineGreysAndAGreyedTrackShowsTheToast()
    {
        var root = Path.Combine(_root, "dl");
        var store = new DownloadStore(() => _api, Path.Combine(root, "music"), root, new FakeFiles());
        var track = Make.Track("Far", Guid.NewGuid());
        _default = Result(tracks: [track]);
        var ui = await Open(store);
        try
        {
            ui.Shell.Offline = true;
            await Type(ui, "far");
            await Settle();
            Assert.Equal(0.4, RowButtons(ui.Window).First(b => b.DataContext is QuickRow { Title: "Far" }).Opacity);
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Null(ui.Shell.Player.Current);
            Assert.Equal("Far", ui.Shell.Toast?.Text);
            Assert.Empty(ui.Shell.RecentSearches.Items);
        }
        finally
        {
            ui.Shell.Offline = false;
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ATrackOnAComputerThatCantPlayActsAsARow()
    {
        var track = Make.Track("Song", Guid.NewGuid());
        _default = Result(tracks: [track]);
        var ui = await Open();
        try
        {
            var blocked = 0;
            ui.Shell.Player.CantPlayHere = () => blocked++;
            ui.Shell.Player.CanPlayHere = false;
            await Type(ui, "song");
            Press(ui.Window, PhysicalKey.Enter);
            await Settle();
            Assert.Equal(1, blocked);
            Assert.Null(ui.Shell.Player.Current);
            Assert.Equal([track.Id], ui.Shell.Player.Attempted!.Single(c => c.Kind == PlaybackCommandKind.PlayTracks).TrackIds);
            Assert.Equal("Song", ui.Shell.RecentSearches.Items[0].Title);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ItWorksInTheSmallestWindow()
    {
        _default = Result(tracks: Enumerable.Range(0, 4).Select(i => Make.Track($"T{i}")).ToArray(),
            albums: Enumerable.Range(0, 3).Select(i => Album($"A{i}")).ToArray(), artists: Enumerable.Range(0, 3).Select(i => Artist($"R{i}")).ToArray());
        var ui = await ViewShell.Create(_api, _engine, name: "quick-small", preferences: new PreferencesStore(Path.Combine(_root, "p2")));
        ui.Shell.Username = "ana";
        var window = ui.Window(768, 640);
        try
        {
            await Settle();
            Assert.True(ui.Shell.Tablet);
            var panel = await Type(new Ui(ui.Shell, window), "t");
            await Settle();
            var dialog = window.GetVisualDescendants().OfType<QuickSearchView>().Single();
            var at = dialog.TranslatePoint(default, window)!.Value;
            Assert.Equal(640, dialog.Bounds.Width, 1);
            Assert.True(at.Y + dialog.Bounds.Height <= 640 - 24 + 1);
            // The last row scrolls into view.
            for (var i = 0; i < 20; i++) Press(window, PhysicalKey.ArrowDown);
            await Settle();
            var showAll = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ShowAllRow");
            var bottom = showAll.TranslatePoint(new Point(0, showAll.Bounds.Height), window)!.Value.Y;
            Assert.True(bottom <= at.Y + dialog.Bounds.Height + 1, $"{bottom} > {at.Y + dialog.Bounds.Height}");
            Assert.Same(panel.ShowAll, panel.Selected);
        }
        finally
        {
            window.Close();
        }
    }
}
