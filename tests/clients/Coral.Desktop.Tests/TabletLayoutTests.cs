using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The tablet layout (#421): under 1024 wide (in the app's units) the 76px rail, the Search page's own field, the
/// volume button, 180px header art and the Up next panel over the content; at 1024 and wider the full layout. The
/// window switches while it is resized, and keeps the page, its scroll position, the search text and Up next.
/// </summary>
[Collection(nameof(Snapshots))]
public class TabletLayoutTests
{
    private static readonly Guid AlbumId = Guid.NewGuid();

    private static ICoralApi Api()
    {
        var api = Make.Api();
        var tracks = Enumerable.Range(1, 40).Select(i => Make.Track($"Track {i}", AlbumId)).ToList();
        api.Album(AlbumId, Arg.Any<CancellationToken>()).Returns(Task.FromResult(new AlbumDto
        {
            Id = AlbumId, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false,
            Tracks = tracks, Genres = [],
        }));
        return api;
    }

    private sealed record Ui(ViewShell View, MainWindow Window)
    {
        public ShellViewModel Shell => View.Shell;
        public T Find<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);
        public T? FindOrNull<T>(string name) where T : Control => Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name);
    }

    private static async Task<Ui> Open(int width, int height = 900, ICoralApi? api = null)
    {
        var view = await ViewShell.Create(api ?? Api(), name: "tablet");
        var window = view.Window(width, height);
        await Pump(() => true);
        return new Ui(view, window);
    }

    private static async Task OpenAlbum(Ui ui)
    {
        var page = new AlbumPageViewModel(ui.Shell, AlbumId);
        ui.Shell.Navigate(page);
        await Pump(() => !page.IsLoading && ui.Window.GetVisualDescendants().OfType<AlbumView>().Any());
    }

    private static async Task Resize(Ui ui, double width, double height = 900)
    {
        ui.Window.Width = width;
        ui.Window.Height = height;
        await Pump(() => ui.Window.ClientSize.Width == width);
        await Pump(() => false, 200);
    }

    private static bool Shown(Ui ui, string name) => ui.FindOrNull<Control>(name) is { IsEffectivelyVisible: true };

    private static void AssertTablet(Ui ui, bool tablet)
    {
        Assert.Equal(tablet, ui.Shell.Tablet);
        Assert.Equal(tablet, Shown(ui, "Rail"));
        Assert.Equal(!tablet, Shown(ui, "Sidebar"));
        Assert.Equal(tablet ? MainWindow.RailWidth : 240, ui.Find<Avalonia.Controls.Grid>("Frame").ColumnDefinitions[0].ActualWidth, 1);
        if (!tablet) return;
        // The initial circle is under the logo and the items, also in the wider rail of macOS.
        var panel = ui.Find<DockPanel>("RailPanel");
        Assert.Equal(panel.Bounds.Width / 2, ui.Find<Button>("RailAccount").Bounds.Center.X, 1.0);
    }

    [AvaloniaFact]
    public async Task TheWindowGoesDownTo768By640()
    {
        var ui = await Open(1440);
        try
        {
            Assert.Equal(768, ui.Window.MinWidth);
            Assert.Equal(640, ui.Window.MinHeight);
            await Resize(ui, 768, 640);
            AssertTablet(ui, true);
            await OpenAlbum(ui);
            // Nothing in the top bar or the album header runs past the content's right edge.
            var content = ui.Find<Panel>("ContentArea");
            var right = content.Bounds.Width;
            foreach (var b in ui.Window.GetVisualDescendants().OfType<AlbumView>().Single().GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible))
                Assert.True(b.TranslatePoint(new Point(b.Bounds.Width, 0), content)!.Value.X <= right + 0.5, $"{b.Name ?? b.GetType().Name} runs past the edge");
        }
        finally
        {
            ui.Window.Close();
        }
    }

    /// <summary>Task 466: the sidebar has a Tracks row, so Playlists shows the Tracks card only in the tablet window.</summary>
    [AvaloniaFact]
    public async Task PlaylistsShowsTheTracksCardOnlyWithoutTheSidebar()
    {
        var api = Api();
        api.FavoritesSummary(Arg.Any<CancellationToken>()).Returns(new FavoritesSummaryDto { Tracks = 0, Albums = 0, Artists = 0 });
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new SearchResult
        {
            Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 40,
        });
        var ui = await Open(1440, api: api);
        try
        {
            var page = new PlaylistsPageViewModel(ui.Shell);
            ui.Shell.Navigate(page);
            await Pump(() => !page.IsLoading && ui.Window.GetVisualDescendants().OfType<PlaylistsView>().Any());
            await Pump(() => false, 200);
            Button Card(string name) => ui.Window.GetVisualDescendants().OfType<PlaylistsView>().Single()
                .GetVisualDescendants().OfType<Button>().First(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);
            Assert.True(Card("Favourites").IsEffectivelyVisible);
            Assert.False(Card("Tracks").IsEffectivelyVisible);

            await Resize(ui, 1023);
            AssertTablet(ui, true);
            Assert.True(Card("Tracks").IsEffectivelyVisible);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task At1023TheTabletLayoutShows()
    {
        var ui = await Open(1023);
        try
        {
            AssertTablet(ui, true);
            ui.Shell.Play(Enumerable.Range(1, 3).Select(i => Make.Track($"T{i}", AlbumId)).ToList(), 0, null);
            await Pump(() => ui.Shell.NowPlaying.ShowsBar);
            await Pump(() => false, 200);
            // As on web: the volume is in the Play on menu, except on this computer's library, which has no such menu.
            Assert.False(Shown(ui, "VolumeSlider"));
            Assert.False(Shown(ui, "MuteButton"));
            ui.Shell.OnThisComputer = true;
            await Pump(() => Shown(ui, "VolumeSlider"));
            Assert.True(Shown(ui, "VolumeSlider"));
            ui.Shell.OnThisComputer = false;
            await OpenAlbum(ui);
            Assert.Equal(180, ui.Window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("headArt")).Bounds.Width, 1);
            ui.Shell.OpenSearch();
            await Pump(() => Shown(ui, "PageSearch"));
            Assert.True(Shown(ui, "PageSearch"));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task At1024TheFullLayoutShows()
    {
        var ui = await Open(1024);
        try
        {
            AssertTablet(ui, false);
            ui.Shell.Play(Enumerable.Range(1, 3).Select(i => Make.Track($"T{i}", AlbumId)).ToList(), 0, null);
            await Pump(() => ui.Shell.NowPlaying.ShowsBar);
            await Pump(() => false, 200);
            Assert.True(Shown(ui, "VolumeSlider"));
            await OpenAlbum(ui);
            Assert.Equal(232, ui.Window.GetVisualDescendants().OfType<Border>().First(b => b.Classes.Contains("headArt")).Bounds.Width, 1);
            ui.Shell.OpenSearch();
            await Pump(() => ui.Window.GetVisualDescendants().OfType<SearchView>().Any());
            Assert.False(Shown(ui, "PageSearch"));
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(950, 180, 24)]
    [InlineData(1440, 232, 32)]
    public async Task TheLoadingHeaderHasTheLoadedHeadersSize(int width, double art, double gap)
    {
        var api = Make.Api();
        var never = new TaskCompletionSource<AlbumDto>();
        var id = Guid.NewGuid();
        api.Album(id, Arg.Any<CancellationToken>()).Returns(never.Task);
        var ui = await Open(width, api: api);
        try
        {
            ui.Shell.Navigate(new AlbumPageViewModel(ui.Shell, id));
            Border? Bone() => ui.Window.GetVisualDescendants().OfType<PageStateView>().SelectMany(v => v.GetVisualDescendants())
                .OfType<Border>().FirstOrDefault(b => b.Classes.Contains("headArt") && b.IsEffectivelyVisible);
            await Pump(() => Bone() is { Bounds.Width: > 0 });
            var bone = Assert.IsType<Border>(Bone());
            Assert.Equal(art, bone.Bounds.Width, 1);
            Assert.Equal(art, bone.Bounds.Height, 1);
            Assert.Equal(gap, bone.Margin.Right, 1);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ResizingKeepsThePageAndItsScrollPosition()
    {
        var ui = await Open(1440, 700);
        try
        {
            await OpenAlbum(ui);
            var page = ui.Shell.CurrentPage;
            var scroller = ui.Find<ScrollViewer>("Scroller");
            scroller.Offset = new Vector(0, 600);
            await Pump(() => false, 100);
            Assert.Equal(600, scroller.Offset.Y, 1);

            await Resize(ui, 900, 700);
            AssertTablet(ui, true);
            Assert.Same(page, ui.Shell.CurrentPage);
            Assert.Equal(600, scroller.Offset.Y, 1);

            await Resize(ui, 1440, 700);
            AssertTablet(ui, false);
            Assert.Same(page, ui.Shell.CurrentPage);
            Assert.Equal(600, scroller.Offset.Y, 1);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ResizingKeepsTheSearchTextAndTheFocusedField()
    {
        var api = Api();
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new SearchResult
        {
            Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 0,
        });
        var ui = await Open(1440, api: api);
        try
        {
            var sidebarField = ui.Find<TextBox>("Search");
            sidebarField.Focus();
            ui.Shell.SearchText = "lenz";
            await Pump(() => ui.Window.GetVisualDescendants().OfType<SearchView>().Any());
            sidebarField.CaretIndex = 2;
            var page = ui.Shell.CurrentPage;
            Assert.IsType<SearchPageViewModel>(page);

            await Resize(ui, 900);
            AssertTablet(ui, true);
            var pageField = ui.Find<TextBox>("PageSearchBox");
            await Pump(() => pageField.IsFocused);
            Assert.Same(page, ui.Shell.CurrentPage);
            Assert.Equal("lenz", ui.Shell.SearchText);
            Assert.Equal("lenz", pageField.Text);
            Assert.True(pageField.IsFocused);
            Assert.Equal(2, pageField.CaretIndex);

            pageField.CaretIndex = 3;
            await Resize(ui, 1440);
            AssertTablet(ui, false);
            await Pump(() => sidebarField.IsFocused);
            Assert.Same(page, ui.Shell.CurrentPage);
            Assert.Equal("lenz", sidebarField.Text);
            Assert.True(sidebarField.IsFocused);
            Assert.Equal(3, sidebarField.CaretIndex);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task UpNextLiesOverTheContentInTabletAndBesideItAt1440()
    {
        var ui = await Open(950);
        try
        {
            await OpenAlbum(ui);
            ui.Shell.Play(Enumerable.Range(1, 3).Select(i => Make.Track($"T{i}", AlbumId)).ToList(), 0, null);
            await Pump(() => ui.Shell.Player.Current is not null);
            var content = ui.Find<Panel>("ContentArea");
            var width = content.Bounds.Width;
            var columns = ui.Shell.CardColumns;
            ui.Shell.NowPlayingOpen = true;
            await Pump(() => false, 200);
            var panel = ui.Find<Border>("UpNextHost");
            Assert.True(panel.IsEffectivelyVisible);
            var panelLeft = panel.TranslatePoint(default, ui.Window)!.Value.X;
            var contentRight = content.TranslatePoint(new Point(content.Bounds.Width, 0), ui.Window)!.Value.X;
            Assert.True(panelLeft < contentRight - 300, "the panel lies over the content");
            Assert.Equal(width, content.Bounds.Width, 1);
            Assert.Equal(columns, ui.Shell.CardColumns);
            Assert.NotEqual(default, panel.BoxShadow);

            await Resize(ui, 1440);
            Assert.True(ui.Shell.NowPlayingOpen);
            panelLeft = panel.TranslatePoint(default, ui.Window)!.Value.X;
            contentRight = content.TranslatePoint(new Point(content.Bounds.Width, 0), ui.Window)!.Value.X;
            Assert.Equal(contentRight, panelLeft, 1);
            Assert.Equal(default, panel.BoxShadow);

            await Resize(ui, 950);
            Assert.True(ui.Shell.NowPlayingOpen);
            Assert.True(panel.IsEffectivelyVisible);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePlaylistPageLightsPlaylistsInTheRail()
    {
        var ui = await Open(950);
        try
        {
            ui.Shell.Navigate(new PlaylistPageViewModel(ui.Shell, Guid.NewGuid(), "Mix"));
            Assert.Equal(NavSection.Playlists, ui.Shell.RailSection);
            Assert.Equal(NavSection.None, ui.Shell.Section);
            ui.Shell.GoFavouritesCommand.Execute(null);
            Assert.True(ui.Shell.RailMenuLit);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheRailMenuHasTheOtherPagesAndSettings()
    {
        var local = Make.Api();
        local.Base.Returns(new Uri("http://127.0.0.1:5036/"));
        var shell = (await ViewShell.Create(local, name: "tablet-local")).Shell;
        Assert.Equal(["Favourites", "Recently played", "Settings"], Labels(shell));

        var remote = (await ViewShell.Create(Make.Api(), name: "tablet-remote")).Shell;
        Assert.Equal(["Favourites", "Recently played", "Downloads", "Settings"], Labels(remote));

        static List<string> Labels(ShellViewModel s) =>
            s.RailMenu().Where(e => e is { IsHeader: false, IsSeparator: false }).Select(e => e.Label).ToList();
    }

    [AvaloniaTheory]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public async Task TheLimitIsInTheAppsUnitsAtAnyScaling(double scaling)
    {
        var ui = await Open(1440);
        try
        {
            // The headless window draws at 1×; give it the display's scaling, as Windows at 125% and 150% would.
            var impl = ui.Window.PlatformImpl!;
            impl.GetType().GetField("<RenderScaling>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(impl, scaling);
            ((Action<double>?)impl.GetType().GetProperty("ScalingChanged")!.GetValue(impl))?.Invoke(scaling);
            Assert.Equal(scaling, ui.Window.RenderScaling);

            await Resize(ui, 1023);
            AssertTablet(ui, true);
            await Resize(ui, 1024);
            AssertTablet(ui, false);
        }
        finally
        {
            ui.Window.Close();
        }
    }

    private static async Task Pump(Func<bool> until, int ms = 5000)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(10);
        }
    }
}
