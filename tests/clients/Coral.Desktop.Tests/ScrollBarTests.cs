using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views.Controls;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The scroll bars can be grabbed with the mouse (#469): the real window on the Tracks page with 30,000 tracks, driven
/// by mouse events. On main the top bar took the press at the top of a page, and only the thin 2px line grabbed the
/// thumb until the bar had expanded.
/// </summary>
[Collection(nameof(Snapshots))]
public class ScrollBarTests
{
    private const int TrackCount = 30_000;

    [AvaloniaFact]
    public async Task TheThumbIsGrabbedAtTheTopOfAPage()
    {
        var (window, page) = await TracksPage();
        try
        {
            var bar = Bar(page);
            var thumb = Thumb(bar, window);
            // At once, 3px into the bar column at the thumb's height.
            var at = new Point(Left(bar, window) + 3, thumb.Center.Y);
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + new Point(0, 200));
            await Pump(TimeSpan.FromMilliseconds(100));
            window.MouseUp(at + new Point(0, 200), MouseButton.Left);

            // The page follows the thumb: 200px of the free track is that share of the scroll range.
            var expected = 200 * bar.Maximum / (bar.Bounds.Height - thumb.Height);
            Assert.InRange(page.Offset.Y, expected * 0.95, expected * 1.05);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task TheWholeColumnGrabsTheThumbAtRest()
    {
        var (window, page) = await TracksPage();
        try
        {
            page.Offset = new Vector(0, 200_000);
            await Pump(TimeSpan.FromMilliseconds(200));
            var bar = Bar(page);
            Assert.False(Wide(bar));
            Assert.Equal(2, Drawn(bar, window).Width, 1);
            var thumb = Thumb(bar, window);
            Assert.True(thumb.Width >= 16, $"the thumb takes the mouse across {thumb.Width}px");

            var at = new Point(Left(bar, window) + 3, thumb.Center.Y);
            var before = page.Offset.Y;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + new Point(0, 50));
            await Pump(TimeSpan.FromMilliseconds(50));
            window.MouseUp(at + new Point(0, 50), MouseButton.Left);
            Assert.True(page.Offset.Y > before + 1000, $"the page moved from {before} to {page.Offset.Y}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ItStaysHeldAndWideWhileTheMouseLeavesSideways()
    {
        var (window, page) = await TracksPage();
        try
        {
            page.Offset = new Vector(0, 200_000);
            await Pump(TimeSpan.FromMilliseconds(200));
            var bar = Bar(page);
            var thumb = Thumb(bar, window);
            var at = thumb.Center;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + new Point(0, 20));
            await Pump(TimeSpan.FromMilliseconds(300));
            Assert.True(Wide(bar));

            window.MouseMove(at + new Point(-300, 40));
            await Pump(ScrollBarReveal.HideDelay + TimeSpan.FromMilliseconds(500));
            Assert.True(Drawn(bar, window).Width >= 16, "the thumb stays wide while it is held");
            Assert.True(Wide(bar), "the bar stays expanded while the thumb is held");
            var before = page.Offset.Y;
            window.MouseMove(at + new Point(-300, 140));
            await Pump(TimeSpan.FromMilliseconds(50));
            Assert.True(page.Offset.Y > before + 1000, "the page still follows");

            // Let go away from the bar: it goes back to the thin line.
            window.MouseUp(at + new Point(-300, 140), MouseButton.Left);
            window.MouseMove(at + new Point(-310, 140));
            // A busy machine runs the timer late, so wait for the bar and not for a fixed time.
            await Pump(ScrollBarReveal.HideDelay + TimeSpan.FromSeconds(5), () => !Wide(bar));
            await Pump(TimeSpan.FromMilliseconds(100));
            Assert.False(Wide(bar));
            Assert.Equal(2, Drawn(bar, window).Width, 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task AClickBelowTheThumbMovesOnePage()
    {
        var (window, page) = await TracksPage();
        try
        {
            page.Offset = new Vector(0, 200_000);
            await Pump(TimeSpan.FromMilliseconds(200));
            var bar = Bar(page);
            var thumb = Thumb(bar, window);
            var at = new Point(Left(bar, window) + 3, thumb.Bottom + 100);
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            await Pump(TimeSpan.FromMilliseconds(100));
            Assert.Equal(200_000 + page.Viewport.Height, page.Offset.Y, 1);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task ALongListKeepsAThumbYouCanHitAndDragsEvenly()
    {
        var (window, page) = await TracksPage();
        try
        {
            var bar = Bar(page);
            var thumb = Thumb(bar, window);
            Assert.True(thumb.Height >= 40, $"the thumb is {thumb.Height}px tall");

            var at = thumb.Center;
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            var offsets = new List<double>();
            for (var i = 1; i <= 20; i++)
            {
                window.MouseMove(at + new Point(0, i * 20));
                await Pump(TimeSpan.FromMilliseconds(20));
                offsets.Add(page.Offset.Y);
            }
            window.MouseUp(at + new Point(0, 400), MouseButton.Left);

            var steps = offsets.Zip(offsets.Skip(1), (a, b) => b - a).ToList();
            Assert.All(steps, s => Assert.True(s > 0, $"steps: {string.Join(", ", steps.Select(x => x.ToString("F0")))}"));
            Assert.True(steps.Max() < steps.Min() * 1.2, $"steps: {string.Join(", ", steps.Select(x => x.ToString("F0")))}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task EveryScrollBarIsCoralsAndTheSidebarGrabsTheSameWay()
    {
        var api = Library(TrackCount);
        var playlists = Enumerable.Range(1, 60).Select(i => new PlaylistSummaryDto
        {
            Id = Guid.NewGuid(), Name = $"Mix {i}", Description = "", TrackCount = 0, DurationInSeconds = 0, Artworks = [],
            CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now,
        }).ToList();
        api.Playlists(Arg.Any<CancellationToken>()).Returns(playlists);
        var ui = await ViewShell.Create(api, name: "scrollbar-everywhere");
        var window = ui.Window();
        try
        {
            ui.Shell.Play(Enumerable.Range(0, 20).Select(i => Make.Track($"Song {i}")).ToList(), 0, null);
            ui.Shell.NowPlayingOpen = true;
            ui.Shell.GoTracksCommand.Execute(null);
            await Pump(TimeSpan.FromSeconds(30), () => ui.Shell.CurrentPage is TracksPageViewModel { IsLoading: false });
            await Pump(TimeSpan.FromMilliseconds(300));

            // Pages, the sidebar, Up next, the card rows: one theme for every bar (Quick search and dialogs too).
            var bars = window.GetVisualDescendants().OfType<ScrollBar>().ToList();
            Assert.True(bars.Count >= 6, $"{bars.Count} bars");
            Assert.All(bars, b => Assert.True(ScrollBarReveal.GetIsEnabled(b)));
            Assert.Contains(window.GetVisualDescendants().OfType<ScrollViewer>(), s => s.FindAncestorOfType<Coral.Desktop.Views.NowPlayingPanel>() is not null);

            var sidebar = window.GetVisualDescendants().OfType<ScrollViewer>()
                .Single(s => s.Extent.Height > s.Viewport.Height && s.GetVisualAncestors().OfType<Control>().Any(a => a.Name == "Sidebar"));
            var bar = Bar(sidebar);
            var thumb = Thumb(bar, window);
            var at = new Point(Left(bar, window) + 3, thumb.Center.Y);
            window.MouseMove(at);
            window.MouseDown(at, MouseButton.Left);
            window.MouseMove(at + new Point(0, 40));
            await Pump(TimeSpan.FromMilliseconds(50));
            window.MouseUp(at + new Point(0, 40), MouseButton.Left);
            Assert.True(sidebar.Offset.Y > 40, $"the sidebar scrolled to {sidebar.Offset.Y}");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task OnWindowsTheBarKeepsOutOfTheResizeBorder()
    {
        var (window, page) = await TracksPage();
        try
        {
            // As MainWindow.ConfigureChrome does on Windows.
            window.Classes.Add("win");
            await Pump(TimeSpan.FromMilliseconds(100));
            var bar = Bar(page);
            var right = bar.TranslatePoint(new Point(bar.Bounds.Width, 0), window)!.Value;
            Assert.Equal(window.Bounds.Width - 8, right.X, 1);
            Assert.Equal(92, right.Y, 1);
        }
        finally { window.Close(); }
    }

    /// <summary>
    /// The bar at rest, wide on hover and held, dark and light, on the real coral server's Albums page. Needs
    /// KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
    /// </summary>
    [AvaloniaFact]
    public async Task BarStatesWithRealMusic()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (RealServer.Url is null || dir is not { Length: > 0 }) return;
        var app = Application.Current!;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "scrollbar-real");
        var window = ui.Window();
        try
        {
            ui.Shell.GoAlbumsCommand.Execute(null);
            var page = window.FindControl<ScrollViewer>("Scroller")!;
            await Pump(TimeSpan.FromSeconds(20), () => ui.Shell.CurrentPage is AlbumsPageViewModel { IsLoading: false } && page.Extent.Height > page.Viewport.Height);
            Directory.CreateDirectory(dir);
            foreach (var theme in new[] { Avalonia.Styling.ThemeVariant.Dark, Avalonia.Styling.ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == Avalonia.Styling.ThemeVariant.Dark ? "dark" : "light";
                page.Offset = default;
                window.MouseMove(new Point(600, 500));
                await Pump(ScrollBarReveal.HideDelay + TimeSpan.FromMilliseconds(500));
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"scrollbar-{t}-rest.png"));
                var bar = Bar(page);
                var at = new Point(Left(bar, window) + 3, Thumb(bar, window).Center.Y);
                window.MouseMove(at);
                await Pump(TimeSpan.FromMilliseconds(400));
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"scrollbar-{t}-hover.png"));
                window.MouseDown(at, MouseButton.Left);
                window.MouseMove(at + new Point(-200, 120));
                await Pump(TimeSpan.FromMilliseconds(400));
                window.CaptureRenderedFrame()?.Save(Path.Combine(dir, $"scrollbar-{t}-held.png"));
                window.MouseUp(at + new Point(-200, 120), MouseButton.Left);
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Default;
        }
    }

    private sealed record Page(Window Window, ScrollViewer Scroller);

    private static async Task<Page> TracksPage()
    {
        var ui = await ViewShell.Create(Library(TrackCount), name: "scrollbar");
        var window = ui.Window();
        ui.Shell.GoTracksCommand.Execute(null);
        var page = window.FindControl<ScrollViewer>("Scroller")!;
        await Pump(TimeSpan.FromSeconds(30), () => ui.Shell.CurrentPage is TracksPageViewModel { IsLoading: false } && page.Extent.Height > 100_000);
        await Pump(TimeSpan.FromMilliseconds(300));
        window.MouseMove(new Point(600, 500));
        return new Page(window, page);
    }

    private static ICoralApi Library(int count)
    {
        var api = Make.Api();
        var album = new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = "Album", Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.Now, Favorited = false,
        };
        IReadOnlyList<TrackDto> tracks = Enumerable.Range(0, count).Select(i => new TrackDto
        {
            Id = Guid.NewGuid(), Title = $"Track {i:D5}", DurationInSeconds = 200, TrackNumber = 1, DiscNumber = 1, Artists = [],
            Album = album, Genres = [], Favorited = false, Format = new AudioFormatDto { SampleRate = 44100, Bitrate = 1000 },
        }).ToList();
        // The Tracks page asks for pages of these 30,000 (the total sizes the list).
        Make.ServeTracks(api, tracks.Select(t => t.Simple()).ToList());
        return api;
    }

    /// <summary>The scroll viewer's own vertical bar (a descendant search finds nested viewers' bars first).</summary>
    private static ScrollBar Bar(ScrollViewer scroller) =>
        scroller.GetVisualChildren().First().GetVisualChildren().OfType<ScrollBar>().Single(b => b.Name == "PART_VerticalScrollBar");

    private static bool Wide(ScrollBar bar) => bar.Classes.Contains("wide");

    private static double Left(ScrollBar bar, Visual window) => bar.TranslatePoint(default, window)!.Value.X;

    /// <summary>The thumb's area in the window, as hit testing sees it.</summary>
    private static Rect Thumb(ScrollBar bar, Visual window)
    {
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
        return new Rect(thumb.Bounds.Size).TransformToAABB(thumb.TransformToVisual(window)!.Value);
    }

    /// <summary>What the thumb draws in the window: the line inside it.</summary>
    private static Rect Drawn(ScrollBar bar, Visual window)
    {
        var thumb = bar.GetVisualDescendants().OfType<Thumb>().Single();
        var line = thumb.GetVisualDescendants().OfType<Border>().First();
        return new Rect(line.Bounds.Size).TransformToAABB(line.TransformToVisual(window)!.Value);
    }

    private static async Task Pump(TimeSpan max, Func<bool>? until = null)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until?.Invoke() == true) return;
            await Task.Delay(20);
        }
    }
}
