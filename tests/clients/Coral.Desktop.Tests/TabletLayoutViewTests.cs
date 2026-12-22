using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Avalonia.VisualTree;

namespace Coral.Desktop.Tests;

/// <summary>
/// The tablet layout (768 to 1023 wide, #421) with real music: Home, an album, Search and the open Up next panel at
/// 950×1530, and Home at 768×640, dark and light, with Windows and macOS chrome. The headless window has no traffic
/// lights, so the macOS shots get them drawn in at 20/20. Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class TabletLayoutViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task TabletScreensWithRealMusic()
    {
        if (RealServer.Url is null || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        try
        {
            foreach (var mac in new[] { false, true })
            {
                Chrome.ForceWindows = !mac;
                Chrome.ForceMac = mac;
                var os = mac ? "mac" : "windows";
                var ui = await ViewShell.Create(await RealServer.SignIn(), name: $"tablet-{os}");
                var shell = ui.Shell;
                shell.Username = (await ui.Api.Me()).Username;
                var window = ui.Window(950, 1530);
                try
                {
                    shell.GoHomeCommand.Execute(null);
                    await Settle(shell);
                    var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
                    var card = home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson);
                    card.OpenCommand.Execute(null);
                    await Settle(shell);
                    var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
                    album.PlayOrPauseCommand.Execute(null);
                    await Pump(() => shell.Player.Current is not null, TimeSpan.FromSeconds(10));
                    var term = album.ArtistLine.Split(' ', StringSplitOptions.RemoveEmptyEntries).First();

                    foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                    {
                        app.RequestedThemeVariant = theme;
                        var t = theme == ThemeVariant.Light ? "light" : "dark";
                        window.Width = 950;
                        window.Height = 1530;
                        shell.NowPlayingOpen = false;
                        shell.GoHomeCommand.Execute(null);
                        await Settle(shell);
                        await Save(window, $"{os}-{t}-950-home.png", mac);
                        card.OpenCommand.Execute(null);
                        await Settle(shell);
                        await Save(window, $"{os}-{t}-950-album.png", mac);
                        shell.NowPlayingOpen = true;
                        await Pump(() => false, TimeSpan.FromSeconds(2));
                        await Save(window, $"{os}-{t}-950-album-up-next.png", mac);
                        shell.NowPlayingOpen = false;
                        shell.SearchText = term;
                        await Settle(shell);
                        await Save(window, $"{os}-{t}-950-search.png", mac);
                        shell.GoHomeCommand.Execute(null);
                        await Settle(shell);
                        window.FindControl<Button>("RailAccount")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        await Pump(() => false, TimeSpan.FromMilliseconds(600));
                        await Save(window, $"{os}-{t}-950-rail-menu.png", mac);
                        window.KeyPressQwerty(Avalonia.Input.PhysicalKey.Escape, Avalonia.Input.RawInputModifiers.None);
                        await Pump(() => false, TimeSpan.FromMilliseconds(300));
                        var bar = window.GetVisualDescendants().OfType<PlayerBar>().First();
                        bar.FindControl<Button>("VolumeButton")!.Flyout!.ShowAt(bar.FindControl<Button>("VolumeButton")!);
                        await Pump(() => false, TimeSpan.FromMilliseconds(600));
                        await Save(window, $"{os}-{t}-950-volume.png", mac);
                        bar.FindControl<Button>("VolumeButton")!.Flyout!.Hide();

                        window.Width = 768;
                        window.Height = 640;
                        await Settle(shell);
                        await Save(window, $"{os}-{t}-768-home.png", mac);
                        card.OpenCommand.Execute(null);
                        await Settle(shell);
                        await Save(window, $"{os}-{t}-768-album.png", mac);
                    }
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Chrome.ForceWindows = false;
            Chrome.ForceMac = false;
            Motion.Override = null;
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    /// <summary>The window's frame; on macOS with the three traffic lights (12px, gap 8, at 20/20) drawn in.</summary>
    private static async Task Save(Window window, string name, bool lights)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        using var frame = window.CaptureRenderedFrame();
        if (frame is null) return;
        var path = Path.Combine(Dir!, name);
        if (!lights)
        {
            frame.Save(path);
            return;
        }
        using var out_ = new RenderTargetBitmap(frame.PixelSize, frame.Dpi);
        using (var ctx = out_.CreateDrawingContext())
        {
            ctx.DrawImage(frame, new Rect(frame.Size));
            var edge = new Pen(new SolidColorBrush(Color.FromArgb(0x33, 0, 0, 0)), 0.5);
            string[] colours = ["#FF5F57", "#FEBC2E", "#28C840"];
            for (var i = 0; i < 3; i++)
                ctx.DrawEllipse(new SolidColorBrush(Color.Parse(colours[i])), edge, new Point(20 + 6 + i * 20, 20 + 6), 6, 6);
        }
        out_.Save(path);
    }

    private static async Task Pump(Func<bool> until, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
