using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;
using NSubstitute;
using Xunit.Abstractions;

namespace Coral.Desktop.Tests;

/// <summary>Task 494: the sidebar's and Up next's edges in the real window, with a real mouse and keys.</summary>
[Collection(nameof(Snapshots))]
public class ResizableBarsTests(ITestOutputHelper output)
{
    private sealed record Widths(double Sidebar, double Content, double UpNext);

    private sealed record Ui(ViewShell View, MainWindow Window, string Folder) : IDisposable
    {
        public ShellViewModel Shell => View.Shell;
        public T Find<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
        public BarEdge SidebarEdge => Find<BarEdge>("SidebarEdge");
        public BarEdge UpNextEdge => Find<BarEdge>("UpNextEdge");
        public bool Shown(string name) => Find<Control>(name).IsEffectivelyVisible;
        public Preferences Saved => new PreferencesStore(Folder).Load();

        public Widths Widths
        {
            get
            {
                Pump();
                var upNext = Find<Border>("UpNextHost");
                return new(Find<Border>(Shell.RailShown ? "Rail" : "Sidebar").Bounds.Width, Find<Panel>("ContentArea").Bounds.Width,
                    upNext.IsVisible ? upNext.Bounds.Width : 0);
            }
        }

        public void Resize(double width)
        {
            Window.Width = width;
            Pump();
        }

        public Point Middle(BarEdge edge) => edge.TranslatePoint(new Point(edge.Bounds.Width / 2, 300), Window)!.Value;

        /// <summary>Presses the edge and moves it by <paramref name="by"/> window pixels, without letting go.</summary>
        public Point Hold(BarEdge edge, double by)
        {
            var from = Middle(edge);
            Window.MouseDown(from, MouseButton.Left);
            for (var i = 1; i <= 5; i++)
            {
                Window.MouseMove(from + new Point(by * i / 5, 0), RawInputModifiers.LeftMouseButton);
                Pump();
            }
            return from + new Point(by, 0);
        }

        public void Drag(BarEdge edge, double by)
        {
            Window.MouseUp(Hold(edge, by), MouseButton.Left);
            Pump();
            // The next press is no double-click.
            Thread.Sleep(600);
        }

        public void DoubleClick(BarEdge edge)
        {
            for (var i = 0; i < 2; i++)
            {
                Window.MouseDown(Middle(edge), MouseButton.Left);
                Window.MouseUp(Middle(edge), MouseButton.Left);
            }
            Pump();
        }

        public void Press(BarEdge edge, PhysicalKey key)
        {
            edge.Focus(NavigationMethod.Tab);
            Window.KeyPressQwerty(key, RawInputModifiers.None);
            Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Pump();
        }

        public void Dispose() => Window.Close();
    }

    private static void Pump()
    {
        for (var i = 0; i < 4; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    private static async Task<Ui> Open(int width = 1280, Preferences? prefs = null, string? folder = null, bool upNext = false, ICoralApi? api = null)
    {
        folder ??= TestTemp.Dir("resizable-bars").FullName;
        var store = new PreferencesStore(folder);
        if (prefs is not null) store.Save(prefs);
        var view = await ViewShell.Create(api, name: "resizable-bars", preferences: store);
        view.Shell.NowPlayingOpen = upNext;
        var ui = new Ui(view, view.Window(width, 800), folder);
        Pump();
        return ui;
    }

    [AvaloniaFact]
    public async Task TheSidebarIsDraggedWithinItsLimitsSnapsAndADoubleClickPutsItBack()
    {
        using var ui = await Open();
        Assert.Equal(new Widths(240, 1040, 0), ui.Widths);
        ui.Drag(ui.SidebarEdge, 60);
        Assert.Equal(new Widths(300, 980, 0), ui.Widths);
        ui.Drag(ui.SidebarEdge, 500);
        Assert.Equal(420, ui.Widths.Sidebar);
        ui.Drag(ui.SidebarEdge, -240);
        Assert.Equal(200, ui.Widths.Sidebar);
        ui.Drag(ui.SidebarEdge, -100);
        Assert.True(ui.Shown("Rail"));
        Assert.False(ui.Shown("Sidebar"));
        Assert.False(ui.Shell.Tablet);
        Assert.Equal(new Widths(MainWindow.RailWidth, 1280 - MainWindow.RailWidth, 0), ui.Widths);
        ui.Drag(ui.SidebarEdge, 160);
        Assert.True(ui.Shown("Sidebar"));
        Assert.Equal(236, ui.Widths.Sidebar);
        ui.DoubleClick(ui.SidebarEdge);
        Assert.Equal(240, ui.Widths.Sidebar);
    }

    [AvaloniaFact]
    public async Task UpNextIsDraggedWithinItsLimitsAndADoubleClickPutsItBack()
    {
        using var ui = await Open(upNext: true);
        Assert.Equal(new Widths(240, 680, 360), ui.Widths);
        ui.Drag(ui.UpNextEdge, -40);
        Assert.Equal(new Widths(240, 640, 400), ui.Widths);
        ui.Drag(ui.UpNextEdge, 400);
        Assert.Equal(300, ui.Widths.UpNext);
        ui.DoubleClick(ui.UpNextEdge);
        Assert.Equal(360, ui.Widths.UpNext);
    }

    [AvaloniaFact]
    public async Task ANewWindowHasBothWidthsAndTheyAreSavedOnceAtTheEndOfADrag()
    {
        string folder;
        using (var ui = await Open(upNext: true))
        {
            folder = ui.Folder;
            var end = ui.Hold(ui.SidebarEdge, 40);
            Assert.Equal(280, ui.Widths.Sidebar);
            Assert.Null(ui.Saved.SidebarWidth);
            ui.Window.MouseUp(end, MouseButton.Left);
            Pump();
            Assert.Equal(280, ui.Saved.SidebarWidth);
            ui.Drag(ui.UpNextEdge, -30);
            Assert.Equal(390, ui.Saved.UpNextWidth);
        }
        using var next = await Open(folder: folder, upNext: true);
        Assert.Equal(new Widths(280, 610, 390), next.Widths);
    }

    [AvaloniaFact]
    public async Task TheArrowKeysMoveAFocusedEdge()
    {
        using var ui = await Open(upNext: true);
        ui.Press(ui.SidebarEdge, PhysicalKey.ArrowRight);
        Assert.Equal(256, ui.Widths.Sidebar);
        for (var i = 0; i < 4; i++) ui.Press(ui.SidebarEdge, PhysicalKey.ArrowLeft);
        Assert.Equal(200, ui.Widths.Sidebar);
        ui.Press(ui.SidebarEdge, PhysicalKey.ArrowLeft);
        Assert.Equal(MainWindow.RailWidth, ui.Widths.Sidebar);
        ui.Press(ui.SidebarEdge, PhysicalKey.ArrowRight);
        Assert.Equal(200, ui.Widths.Sidebar);
        ui.Press(ui.UpNextEdge, PhysicalKey.ArrowLeft);
        Assert.Equal(376, ui.Widths.UpNext);
    }

    [AvaloniaFact]
    public async Task AScreenReaderReadsTheEdgeAsASlider()
    {
        using var ui = await Open();
        Assert.Equal("Width of the sidebar", AutomationProperties.GetName(ui.SidebarEdge));
        Assert.Equal("Width of Up next", AutomationProperties.GetName(ui.UpNextEdge));
        var value = Assert.IsAssignableFrom<IRangeValueProvider>(ControlAutomationPeer.CreatePeerForElement(ui.SidebarEdge));
        Assert.Equal(240, value.Value);
        value.SetValue(300);
        Assert.Equal(300, ui.Widths.Sidebar);
    }

    [AvaloniaFact]
    public async Task TheContentKeeps420AndTheChosenWidthsComeBackInALargerWindow()
    {
        using var ui = await Open(1500, new Preferences(SidebarWidth: 420, UpNextWidth: 560), upNext: true);
        Assert.Equal(new Widths(420, 520, 560), ui.Widths);
        ui.Resize(1100);
        Assert.Equal(new Widths(380, 420, 300), ui.Widths);
        // No room: a drag outwards stops at once, and the chosen widths stay saved.
        ui.Drag(ui.SidebarEdge, 100);
        ui.Drag(ui.UpNextEdge, -100);
        Assert.Equal(new Widths(380, 420, 300), ui.Widths);
        Assert.Equal(420, ui.Saved.SidebarWidth);
        Assert.Equal(560, ui.Saved.UpNextWidth);
        ui.Resize(1024);
        Assert.Equal(new Widths(244, 420, 360), ui.Widths);
        Assert.False(ui.UpNextEdge.IsVisible);
        ui.Resize(1000);
        Assert.True(ui.Shell.Tablet);
        Assert.False(ui.SidebarEdge.IsVisible);
        Assert.False(ui.UpNextEdge.IsVisible);
        // The tablet layout: Up next lies over the content.
        Assert.Equal(new Widths(MainWindow.RailWidth, 1000 - MainWindow.RailWidth, 360), ui.Widths);
        ui.Resize(1500);
        Assert.Equal(new Widths(420, 520, 560), ui.Widths);
    }

    [AvaloniaFact]
    public async Task UpNextHoldsItsWidthWhileTheSidebarIsDraggedAndOnlyTheSidebarIsSaved()
    {
        using var ui = await Open(1280, new Preferences(SidebarWidth: 420, UpNextWidth: 560), upNext: true);
        Assert.Equal(new Widths(420, 420, 440), ui.Widths);
        var end = ui.Hold(ui.SidebarEdge, -100);
        Assert.Equal(new Widths(320, 520, 440), ui.Widths);
        ui.Window.MouseUp(end, MouseButton.Left);
        Assert.Equal(new Widths(320, 420, 540), ui.Widths);
        Assert.Equal(320, ui.Saved.SidebarWidth);
        Assert.Equal(560, ui.Saved.UpNextWidth);
    }

    /// <summary>As the web's: half after a short hover, full while dragged and with keyboard focus, on the bar's own edge.</summary>
    [AvaloniaFact]
    public async Task TheEdgesLineShowsOnHoverDragAndKeyboardFocus()
    {
        using var ui = await Open();
        var line = ui.SidebarEdge.Child!;
        async Task Wait(int ms)
        {
            for (var clock = Stopwatch.StartNew(); clock.ElapsedMilliseconds < ms; await Task.Delay(10)) Pump();
        }
        Assert.Equal(239, line.TranslatePoint(default, ui.Window)!.Value.X);
        Assert.Equal(2, line.Bounds.Width);
        Assert.Equal(0, line.Opacity);
        var at = ui.Middle(ui.SidebarEdge);
        ui.Window.MouseMove(at);
        Pump();
        Assert.Equal(0, line.Opacity); // the delay
        await Wait(500);
        Assert.Equal(0.5, line.Opacity);
        ui.Window.MouseDown(at, MouseButton.Left);
        await Wait(300);
        Assert.Equal(1, line.Opacity);
        ui.Window.MouseUp(at, MouseButton.Left);
        ui.Window.MouseMove(at + new Point(300, 0));
        await Wait(300);
        Assert.Equal(0, line.Opacity);
        // A click gives the edge focus, but shows no line: the line is for the keyboard.
        Assert.True(ui.SidebarEdge.IsFocused);
        Assert.Equal(0, line.Opacity);
        ui.Find<TextBox>("Search").Focus(NavigationMethod.Tab);
        ui.SidebarEdge.Focus(NavigationMethod.Tab);
        await Wait(300);
        Assert.Equal(1, line.Opacity);
    }

    [AvaloniaFact]
    public async Task TheNarrowSidebarStaysNarrowAcrossASmallWindow()
    {
        using var ui = await Open(prefs: new Preferences(SidebarWidth: 76));
        Assert.True(ui.Shown("Rail"));
        ui.Resize(1000);
        ui.Resize(1280);
        Assert.True(ui.Shown("Rail"));
        Assert.True(ui.SidebarEdge.IsVisible);
        ui.Drag(ui.SidebarEdge, 200);
        Assert.Equal(276, ui.Widths.Sidebar);
    }

    [AvaloniaFact]
    public async Task At150PercentTheEdgeFollowsTheMouse()
    {
        using var ui = await Open(1800, new Preferences(Zoom: 1.5));
        Assert.Equal(1.5, Zoom.Shared.Value);
        ui.Drag(ui.SidebarEdge, 90);
        Assert.Equal(300, ui.Widths.Sidebar);
    }

    /// <summary>At 110 % the window is a fraction wide in the app's own units: 1100.9 and 1163.6.</summary>
    [AvaloniaTheory]
    [InlineData(1211, 420, 380, 300)]
    [InlineData(1280, 240, 240, 503)]
    public async Task InAWindowAFractionWideNoRoomKeepsTheChosenWidths(int window, double sidebar, double shownSidebar, double shownUpNext)
    {
        using var ui = await Open(window, new Preferences(Zoom: 1.1, SidebarWidth: sidebar, UpNextWidth: 560), upNext: true);
        void Unchanged()
        {
            var shown = ui.Widths;
            Assert.Equal(shownSidebar, shown.Sidebar, 1.0);
            Assert.Equal(shownUpNext, shown.UpNext, 1.0);
            Assert.Equal(sidebar, ui.Saved.SidebarWidth);
            Assert.Equal(560, ui.Saved.UpNextWidth);
        }
        Unchanged();
        foreach (var by in new[] { 100, 1 })
        {
            ui.Drag(ui.SidebarEdge, by);
            ui.Drag(ui.UpNextEdge, -by);
            Unchanged();
        }
        ui.Press(ui.SidebarEdge, PhysicalKey.ArrowRight);
        ui.Press(ui.UpNextEdge, PhysicalKey.ArrowLeft);
        Unchanged();
        ui.Resize(1760);
        Assert.Equal(sidebar, ui.Widths.Sidebar, 1.0);
        Assert.Equal(560, ui.Widths.UpNext, 1.0);
    }

    [AvaloniaFact]
    public async Task UpNextClosedDuringADragEndsIt()
    {
        using var ui = await Open(upNext: true);
        var at = ui.Hold(ui.UpNextEdge, -40);
        ui.Shell.NowPlayingOpen = false;
        Pump();
        ui.Window.MouseMove(at - new Point(100, 0), RawInputModifiers.LeftMouseButton);
        ui.Window.MouseUp(at, MouseButton.Left);
        ui.Shell.NowPlayingOpen = true;
        Pump();
        Assert.Equal(400, ui.Widths.UpNext);
    }

    [AvaloniaFact]
    public async Task TheNarrowSidebarHasTheSearchPagesFieldAndTheTextMovesToIt()
    {
        using var ui = await Open();
        ui.Shell.OpenSearch();
        Pump();
        Assert.False(ui.Shown("PageSearch"));
        ui.Window.FocusSearchField();
        ui.Shell.SidebarWidth = 76;
        ui.Resize(1281);
        Assert.True(ui.Shown("PageSearch"));
        Assert.True(ui.Find<TextBox>("PageSearchBox").IsFocused);
        // Its circle opens the menu that has Settings.
        Assert.True(ui.Shown("RailAccount"));
        Assert.Contains(ui.Shell.RailMenu(), entry => entry.Label == "Settings");
    }

    private static IReadOnlyList<SimpleAlbumDto> Albums(IReadOnlyList<SimpleAlbumDto> from, int count) =>
        Enumerable.Range(0, count).Select(i => from[i % from.Count] with { Id = Guid.NewGuid(), Name = $"Album {i}", CreatedAt = DateTimeOffset.UnixEpoch.AddDays(i) }).ToList();

    private static async Task OpenAlbums(Ui ui)
    {
        ui.Shell.GoAlbumsCommand.Execute(null);
        var end = Stopwatch.StartNew();
        while (end.ElapsedMilliseconds < 10_000 && !ui.Window.GetVisualDescendants().OfType<CardTile>().Any())
        {
            Pump();
            await Task.Delay(10);
        }
        Pump();
    }

    private static SimpleAlbumDto Album(int i) => new()
    {
        Id = Guid.NewGuid(), Name = $"Album {i}", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    [AvaloniaFact]
    public async Task ADragLaysOutOnlyTheCardsNearTheWindow()
    {
        var api = Make.Api();
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Albums([Album(1)], 3000));
        using var ui = await Open(1908, api: api);
        await OpenAlbums(ui);
        int Cards() => ui.Window.GetVisualDescendants().OfType<CardTile>().Count();
        var columns = ui.Shell.CardColumns;
        Assert.InRange(Cards(), 1, 120);
        var end = ui.Hold(ui.SidebarEdge, 170);
        Assert.NotEqual(columns, ui.Shell.CardColumns);
        Assert.InRange(Cards(), 1, 120);
        ui.Window.MouseUp(end, MouseButton.Left);
        Pump();
        // All of them are there: the page is as high as 3,000 albums in the new columns.
        var grid = ui.Window.GetVisualDescendants().OfType<CardGrid>().First(g => g.IsEffectivelyVisible);
        var tile = grid.Children[0].Bounds;
        Assert.Equal(Math.Ceiling(3000.0 / ui.Shell.CardColumns) * (tile.Height + 24), grid.Bounds.Height, 1.0 * 3000 / ui.Shell.CardColumns);
        Assert.Equal(ui.Shell.CardColumns, grid.Children.Count(c => c.Bounds.Y == 0));
        // Scrolled far down, the cards there show, in order.
        ui.Find<ScrollViewer>("Scroller").Offset = new Vector(0, grid.Bounds.Height / 2);
        Pump();
        Assert.InRange(Cards(), 1, 120);
        var shown = grid.Children.Select(c => ((CardViewModel)c.DataContext!).Title).ToList();
        Assert.Equal(shown.OrderByDescending(t => int.Parse(t.Split(' ')[1])), shown);
    }

    /// <summary>Real music for the pull request. Opt-in: CORAL_VIEW_OUT and KIRUNA_SERVICE_CORAL_URL.</summary>
    [AvaloniaFact]
    public async Task ShotsWithRealMusic()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (RealServer.Url is null || dir is not { Length: > 0 }) return;
        Directory.CreateDirectory(dir);
        var app = Application.Current!;
        using var ui = await Open(1440, api: await RealServer.SignIn());
        ui.Shell.Username = (await ui.View.Api.Me()).Username;
        await OpenAlbums(ui);
        var albums = Assert.IsType<AlbumsPageViewModel>(ui.Shell.CurrentPage);
        await ui.Shell.PlayFromStart(albums.Cards[0].Target!);
        async Task Save(string name, double window, double sidebar, double upNext, bool open = true)
        {
            ui.Shell.SidebarWidth = sidebar;
            ui.Shell.UpNextWidth = upNext;
            ui.Shell.NowPlayingOpen = open;
            ui.Resize(window - 1);
            ui.Resize(window);
            for (var i = 0; i < 60; i++)
            {
                Pump();
                await Task.Delay(20);
            }
            using var frame = ui.Window.CaptureRenderedFrame();
            frame!.Save(Path.Combine(dir, $"bars-{name}.png"));
        }
        try
        {
            foreach (var theme in new[] { ThemeVariant.Light, ThemeVariant.Dark })
            {
                app.RequestedThemeVariant = theme;
                await Save($"{theme}-narrow", 1440, 76, 360);
            }
            await Save("normal", 1440, 240, 360);
            await Save("widest", 1440, 420, 560);
            await Save("widest-1100", 1100, 420, 560);
            ui.Shell.OpenSearch();
            await Save("narrow-search", 1280, 76, 360, open: false);
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    /// <summary>
    /// The times of a drag with real covers. Opt-in: CORAL_DRAG_TIMES=1 and KIRUNA_SERVICE_CORAL_URL, in a Release build.
    /// </summary>
    [AvaloniaTheory]
    [InlineData("Albums", 3000)]
    [InlineData("Artist", 300)]
    public async Task DragTimes(string page, int count)
    {
        if (Environment.GetEnvironmentVariable("CORAL_DRAG_TIMES") is null || RealServer.Url is null) return;
        var real = await RealServer.SignIn();
        var albums = Albums(await real.AllAlbums(), count);
        var api = Make.Api();
        api.Resolve(Arg.Any<string?>()).Returns(call => real.Resolve(call.Arg<string?>()));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        api.Artist(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Guid.NewGuid(), Name = "Artist", Favorited = false, Releases = albums, FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        using var ui = await Open(1908, api: api);
        ui.Window.Height = 1000;
        if (page == "Albums") await OpenAlbums(ui);
        else
        {
            ui.Shell.OpenArtist(Guid.NewGuid(), "Artist");
            ui.Shell.CurrentPage!.ListView = false;
        }
        for (var i = 0; i < 150; i++)
        {
            Pump();
            await Task.Delay(20);
        }
        List<double> layout = [], frames = [];
        ui.SidebarEdge.Moved += _ =>
        {
            var clock = Stopwatch.StartNew();
            ui.Window.UpdateLayout();
            layout.Add(clock.Elapsed.TotalMilliseconds);
        };
        var cards = ui.Window.GetVisualDescendants().OfType<CardTile>().Count();
        var from = ui.Middle(ui.SidebarEdge);
        ui.Window.MouseDown(from, MouseButton.Left);
        for (var i = 1; i <= 300; i++)
        {
            var clock = Stopwatch.StartNew();
            ui.Window.MouseMove(from + new Point(170 * Math.Abs(Math.Sin(i / 12.0)), 0), RawInputModifiers.LeftMouseButton);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            frames.Add(clock.Elapsed.TotalMilliseconds);
        }
        ui.Window.MouseUp(from, MouseButton.Left);
        string Line(List<double> ms)
        {
            ms.Sort();
            return $"{ms[ms.Count / 2]:0.0}/{ms[(int)(ms.Count * .95)]:0.0}/{ms[^1]:0.0}";
        }
        output.WriteLine($"{page}, {count} albums, {cards} cards drawn. Median/95 %/longest ms: layout {Line(layout)}, frame {Line(frames)}");
    }
}
