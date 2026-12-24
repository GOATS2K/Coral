using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Zoom on the kiruna <c>coral</c> server's real music: Home, an album, Settings and the album's menu at 80, 150 and
/// 200 %, in the smallest window and a 1440×900 one (which grows to the zoom's minimum). Saves zoom-*.png to
/// CORAL_VIEW_OUT. Returns at once without KIRUNA_SERVICE_CORAL_URL.
/// </summary>
[Collection(nameof(Snapshots))]
public class ZoomScreenshotTests
{
    [AvaloniaFact]
    public async Task ZoomedScreensDrawRealMusic()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        try
        {
            foreach (var zoom in new[] { 0.8, 1.5, 2 })
            foreach (var normal in new[] { false, true })
            {
                var prefs = new PreferencesStore(Path.Combine(TestTemp.Root, "coral-zoom-shots", Guid.NewGuid().ToString("N")));
                prefs.Save(new Preferences(Zoom: zoom));
                var ui = await ViewShell.Create(await RealServer.SignIn(), name: "zoom-shots", preferences: prefs);
                var shell = ui.Shell;
                var size = normal ? new Size(1440, 900) : ShellViewModel.SmallestLayout * zoom;
                var window = ui.Window((int)size.Width, (int)size.Height);
                var name = $"zoom-{Math.Round(zoom * 100)}-{(normal ? "normal" : "smallest")}";
                try
                {
                    Assert.Equal(zoom, Zoom.Shared.Value);
                    Assert.True(window.ClientSize.Width >= 768 * zoom && window.ClientSize.Height >= 640 * zoom, $"{window.ClientSize}");
                    shell.GoHomeCommand.Execute(null);
                    await Settle(shell);
                    var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
                    await Save(window, dir, $"{name}-home.png");

                    home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson).OpenCommand.Execute(null);
                    await Settle(shell);
                    var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
                    shell.Play(album.Tracks.Select(t => t.Track).ToList(), 0, null);
                    await Settle(shell);
                    await Save(window, dir, $"{name}-album.png");

                    var more = window.GetVisualDescendants().OfType<Button>()
                        .First(b => AutomationProperties.GetName(b) == "More" && b.IsEffectivelyVisible && b.Classes.Contains("circle40"));
                    var menu = MenuHost.Show(more, shell.MenuFor(album)!, atPointer: false);
                    await Save(window, dir, $"{name}-menu.png");
                    menu.Close();

                    shell.GoSettingsCommand.Execute(null);
                    await Settle(shell);
                    await Save(window, dir, $"{name}-settings.png");
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Motion.Override = null;
        }
    }

    /// <summary>Windows' caption buttons (Coral's own) at 200 %: zoom-200-windows-home.png.</summary>
    [AvaloniaFact]
    public async Task WindowsCaptionButtonsZoom()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        Chrome.ForceWindows = true;
        var prefs = new PreferencesStore(Path.Combine(TestTemp.Root, "coral-zoom-shots", Guid.NewGuid().ToString("N")));
        prefs.Save(new Preferences(Zoom: 2));
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "zoom-shots", preferences: prefs);
        var window = ui.Window();
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            await Settle(ui.Shell);
            await Save(window, Environment.GetEnvironmentVariable("CORAL_VIEW_OUT"), "zoom-200-windows-home.png");
        }
        finally
        {
            window.Close();
            Chrome.ForceWindows = false;
            Motion.Override = null;
        }
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string? dir, string name)
    {
        if (dir is not { Length: > 0 }) return;
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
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
