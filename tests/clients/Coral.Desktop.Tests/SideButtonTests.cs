using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;
using Coral.Desktop.ViewModels;
using NSubstitute;
using static Coral.Desktop.Tests.FakeHubData;

namespace Coral.Desktop.Tests;

/// <summary>
/// The mouse's back (XButton1) and forward (XButton2) buttons in the main window: one step through history, and the
/// press does nothing else. Nothing with a dialog up or signed out; with a menu open, the press only closes it.
/// </summary>
[Collection(nameof(Snapshots))]
public class SideButtonTests
{
    private const MouseButton Back = MouseButton.XButton1;
    private const MouseButton Forward = MouseButton.XButton2;

    /// <summary>A Search page with one album card and one track row.</summary>
    private static ICoralApi Api()
    {
        var api = Make.Api();
        var album = new SimpleAlbumDto { Id = Guid.NewGuid(), Name = "Blue Hours", Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false };
        var t = Make.Track("Night Drive", album.Id, "Mira Vale");
        var full = new TrackDto
        {
            Id = t.Id, Title = t.Title, DurationInSeconds = t.DurationInSeconds, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [],
            Favorited = false, Format = t.Format, Album = album,
        };
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(new SearchResult
        {
            Albums = [album], Artists = [], Tracks = [full], TotalAlbums = 1, TotalArtists = 0, TotalTracks = 1,
        }));
        return api;
    }

    private sealed record Ui(ViewShell View, MainWindow Window)
    {
        public ShellViewModel Shell => View.Shell;
    }

    private static async Task<Ui> Open(string name, IAudioEngine? engine = null)
    {
        var view = await ViewShell.Create(Api(), engine, name: $"side-{name}");
        var window = view.Window();
        await Settle();
        return new Ui(view, window);
    }

    /// <summary>Playlists, then a Search page whose card and row have drawn.</summary>
    private static async Task<SearchPageViewModel> ToSearch(Ui ui)
    {
        ui.Shell.GoPlaylistsCommand.Execute(null);
        var page = new SearchPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        page.Query = "night";
        await Until(() => Find(ui.Window, "tr") is not null && Find(ui.Window, "card") is not null);
        return page;
    }

    private static Button? Find(Visual root, string cls) =>
        root.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains(cls) && b.IsEffectivelyVisible && b.Bounds.Width > 0);

    private static Point Centre(Visual c, Window window) => c.TranslatePoint(new Point(c.Bounds.Width / 2, c.Bounds.Height / 2), window)!.Value;

    private static async Task Press(Window window, Point at, MouseButton button)
    {
        window.MouseMove(at);
        window.MouseDown(at, button);
        window.MouseUp(at, button);
        await Settle();
    }

    private static Task Press(Window window, Visual over, MouseButton button) => Press(window, Centre(over, window), button);

    private static ContextMenu? OpenMenu(Window window) => window.GetVisualDescendants().OfType<ContextMenu>().FirstOrDefault(m => m.IsOpen);

    private static async Task Settle()
    {
        for (var i = 0; i < 5; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }

    private static async Task Until(Func<bool> done)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!done() && DateTime.UtcNow < end) await Settle();
        Assert.True(done());
    }

    [AvaloniaFact]
    public async Task BackThenForward()
    {
        var ui = await Open("back");
        try
        {
            var search = await ToSearch(ui);
            var content = ui.Window.FindControl<Control>("ContentArea")!;
            await Press(ui.Window, content, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.True(ui.Shell.CanGoForward);
            await Press(ui.Window, content, Forward);
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    /// <summary>Under 1024 wide (#421): over the rail's logo (a drag area) and a rail item, back and forward still work.</summary>
    [AvaloniaFact]
    public async Task OverTheRail()
    {
        var ui = await Open("rail");
        try
        {
            ui.Window.Width = 950;
            await Settle();
            Assert.True(ui.Shell.Tablet);
            var search = await ToSearch(ui);
            var logo = ui.Window.FindControl<Control>("RailLogo")!;
            await Press(ui.Window, logo, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            await Press(ui.Window, ui.Window.FindControl<Control>("RailSearch")!, Forward);
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task NothingToGoTo()
    {
        var ui = await Open("nothing");
        try
        {
            ui.Shell.GoPlaylistsCommand.Execute(null);
            await Settle();
            var page = ui.Shell.CurrentPage;
            var content = ui.Window.FindControl<Control>("ContentArea")!;
            await Press(ui.Window, content, Back);
            Assert.Same(page, ui.Shell.CurrentPage);
            await Press(ui.Window, content, Forward);
            Assert.Same(page, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverATrackRowNothingPlays()
    {
        var ui = await Open("row");
        try
        {
            await ToSearch(ui);
            var row = Find(ui.Window, "tr")!;
            await Press(ui.Window, row, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.Null(ui.View.Player.Current);
            Assert.False(row.IsFocused);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverACardNothingOpens()
    {
        var ui = await Open("card");
        try
        {
            var search = await ToSearch(ui);
            await Press(ui.Window, Find(ui.Window, "card")!, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            // The card didn't open its album: forward is still the Search page.
            ui.Shell.GoForwardCommand.Execute(null);
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.False(ui.Shell.CanGoForward);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverTheEmptySearchFieldSearchDoesNotOpen()
    {
        var ui = await Open("search");
        try
        {
            ui.Shell.GoPlaylistsCommand.Execute(null);
            await Settle();
            var field = ui.Window.FindControl<TextBox>("Search")!;
            var at = field.TranslatePoint(new Point(20, field.Bounds.Height / 2), ui.Window)!.Value;
            await Press(ui.Window, at, Back);
            await Press(ui.Window, at, Forward);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.False(field.IsFocused);

            ui.Shell.GoDownloadsCommand.Execute(null);
            await Settle();
            await Press(ui.Window, at, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task NothingWithADialogOpen()
    {
        var ui = await Open("dialog");
        try
        {
            var search = await ToSearch(ui);
            var dialog = new ConfirmDialog("Delete it?", "It goes.", "Delete", () => Task.CompletedTask);
            ui.Shell.Modal = dialog;
            await Settle();
            await Press(ui.Window, ui.Window.GetVisualDescendants().OfType<ContentControl>().First(c => c.Name == "Dialog" && c.IsEffectivelyVisible), Back);
            await Press(ui.Window, new Point(1300, 300), Back); // the scrim
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.Same(dialog, ui.Shell.Modal);
            // Neither do the browser keys.
            ui.Window.KeyPress(Key.BrowserBack, RawInputModifiers.None, PhysicalKey.BrowserBack, null);
            await Settle();
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task WithAMenuOpenThePressClosesIt()
    {
        var ui = await Open("menu");
        try
        {
            var search = await ToSearch(ui);
            var row = Find(ui.Window, "tr")!;
            await Press(ui.Window, row, MouseButton.Right);
            // The menu draws in the window's overlay layer, as in the app (OverlayPopups): the headless window has no
            // native popups (HeadlessWindowImpl.CreatePopup returns null), so Avalonia uses an OverlayPopupHost.
            var menu = OpenMenu(ui.Window)!;
            var host = menu.FindAncestorOfType<OverlayPopupHost>()!;
            Assert.Same(OverlayLayer.GetOverlayLayer(ui.Window), host.GetVisualParent());
            Assert.True(LightDismissOverlayLayer.GetLightDismissOverlayLayer(ui.Window)!.IsVisible);

            // Over the card, under the dismiss layer: the menu closes and nothing else happens.
            await Press(ui.Window, Find(ui.Window, "card")!, Back);
            Assert.Null(OpenMenu(ui.Window));
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.Null(ui.View.Player.Current);

            await Press(ui.Window, Find(ui.Window, "card")!, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task APressInsideAMenuClosesIt()
    {
        var ui = await Open("in-menu");
        try
        {
            var search = await ToSearch(ui);
            await Press(ui.Window, Find(ui.Window, "tr")!, MouseButton.Right);
            var menu = OpenMenu(ui.Window)!;
            var item = menu.GetVisualDescendants().OfType<MenuItem>().First(i => i.IsEffectivelyEnabled && i.Bounds.Height > 0);
            await Press(ui.Window, item, Forward);
            Assert.Null(OpenMenu(ui.Window));
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.Null(ui.View.Player.Current);
            Assert.Empty(ui.View.Player.Queue);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task APressClosesTheBannerMenu()
    {
        var ui = await Open("banner", new NoAudioEngine());
        try
        {
            var hub = new FakeHub { Snapshot = Snapshot([Device(Guid.NewGuid(), "Phone", PlaybackDeviceKind.Phone)], null) };
            await ui.Shell.PlayOn.Connect(hub, Guid.NewGuid());
            var search = await ToSearch(ui);
            ui.View.Player.Play([new QueueItem(Make.Track("A"), null)]);
            await Settle();
            Assert.True(ui.Shell.Toast is { OpensMenu: true });
            var flyout = () => (Flyout?)typeof(MainWindow).GetField("_bannerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(ui.Window);

            // Inside the menu.
            ui.Shell.ToastPillCommand.Execute(null);
            await Settle();
            Assert.True(flyout()!.IsOpen);
            var inside = ((Control)flyout()!.Content!).GetVisualDescendants().OfType<Button>().First(b => b.Bounds.Height > 0);
            await Press(ui.Window, inside, Back);
            Assert.False(flyout()!.IsOpen);
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.Empty(hub.Transfers);

            // Outside it.
            ui.Shell.ToastPillCommand.Execute(null);
            await Settle();
            Assert.True(flyout()!.IsOpen);
            await Press(ui.Window, Find(ui.Window, "card")!, Back);
            Assert.False(flyout()!.IsOpen);
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverThePlayerBarNothingChanges()
    {
        var ui = await Open("bar");
        try
        {
            await ToSearch(ui);
            ui.View.Player.Play([new QueueItem(Make.Track("A"), null)]);
            await Settle();
            var playing = ui.View.Player.Playing;
            var play = ui.Window.GetVisualDescendants().OfType<PlayerBar>().Single().GetVisualDescendants().OfType<Button>()
                .First(b => ToolTip.GetTip(b) is "Play" or "Pause");
            await Press(ui.Window, play, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.Equal(playing, ui.View.Player.Playing);

            var position = ui.View.Player.Position;
            var seek = ui.Window.GetVisualDescendants().OfType<Bar>().First(b => b.IsEffectivelyVisible);
            await Press(ui.Window, seek, Forward);
            Assert.IsType<SearchPageViewModel>(ui.Shell.CurrentPage);
            Assert.Equal(position, ui.View.Player.Position);
            Assert.False(seek.IsDragging);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverUpNextNothingPlays()
    {
        var ui = await Open("upnext");
        try
        {
            await ToSearch(ui);
            ui.View.Player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null), new QueueItem(Make.Track("C"), null)]);
            ui.Shell.NowPlayingOpen = true;
            var panel = ui.Window.GetVisualDescendants().OfType<NowPlayingPanel>().Single();
            await Until(() => Find(panel, "tr") is not null);
            var current = ui.View.Player.Current;
            var queue = ui.View.Player.Queue.Select(q => q.Track.Id).ToList();
            await Press(ui.Window, Find(panel, "tr")!, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.Same(current, ui.View.Player.Current);
            Assert.Equal(queue, ui.View.Player.Queue.Select(q => q.Track.Id));
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverATextFieldItTakesNoFocus()
    {
        var ui = await Open("field");
        try
        {
            ui.Shell.GoPlaylistsCommand.Execute(null);
            ui.Shell.Navigate(new AccountPageViewModel(ui.Shell));
            TextBox? Field() => ui.Window.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Classes.Contains("field") && t.IsEffectivelyVisible);
            await Until(() => Field() is not null);
            var field = Field()!;
            await Press(ui.Window, field, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            Assert.False(field.IsFocused);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task OverTheDragAreas()
    {
        var ui = await Open("drag");
        try
        {
            var search = await ToSearch(ui);
            var top = ui.Window.FindControl<Control>("TopBar")!;
            // The top bar's empty middle (the back/forward buttons are on its left).
            var at = top.TranslatePoint(new Point(top.Bounds.Width / 2, top.Bounds.Height / 2), ui.Window)!.Value;
            Assert.IsNotType<Button>(ui.Window.InputHitTest(at));
            await Press(ui.Window, at, Back);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            await Press(ui.Window, ui.Window.FindControl<Control>("DragArea")!, Forward);
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task NothingOnTheSignInPage()
    {
        var ui = await Open("signin");
        try
        {
            await ToSearch(ui);
            ui.Shell.SignOut();
            await Settle();
            await Press(ui.Window, new Point(720, 450), Back);
            await Press(ui.Window, new Point(720, 450), Forward);
            Assert.Null(ui.Shell.CurrentPage);
            ui.Shell.SideButton(back: true);
            Assert.Null(ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task NothingWhileSetupShows()
    {
        var ui = await Open("setup");
        try
        {
            var search = await ToSearch(ui);
            // Setup's step 2 over a signed-in shell.
            ui.Shell.Setup = new SetupViewModel(ui.Shell, new Uri("http://127.0.0.1:1/"), "127.0.0.1:1") { Step = SetupStep.Music };
            await Settle();
            await Press(ui.Window, new Point(720, 450), Back);
            await Press(ui.Window, new Point(720, 450), Forward);
            ui.Window.KeyPress(Key.BrowserBack, RawInputModifiers.None, PhysicalKey.BrowserBack, null);
            await Settle();
            ui.Shell.SideButton(back: true);
            Assert.Same(search, ui.Shell.CurrentPage);
            Assert.NotNull(ui.Shell.Setup);
            // Once setup is done, they work again.
            ui.Shell.Setup = null;
            ui.Shell.SideButton(back: true);
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }

    [AvaloniaFact]
    public async Task TheBrowserKeys()
    {
        var ui = await Open("keys");
        try
        {
            var search = await ToSearch(ui);
            ui.Window.KeyPress(Key.BrowserBack, RawInputModifiers.None, PhysicalKey.BrowserBack, null);
            await Settle();
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            ui.Window.KeyPress(Key.BrowserForward, RawInputModifiers.None, PhysicalKey.BrowserForward, null);
            await Settle();
            Assert.Same(search, ui.Shell.CurrentPage);
            // X11 sends only the physical key.
            ui.Window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.BrowserBack, null);
            await Settle();
            Assert.IsType<PlaylistsPageViewModel>(ui.Shell.CurrentPage);
            ui.Window.KeyPress(Key.None, RawInputModifiers.None, PhysicalKey.BrowserForward, null);
            await Settle();
            Assert.Same(search, ui.Shell.CurrentPage);
        }
        finally { ui.Window.Close(); }
    }
}
