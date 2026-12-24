using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Settings › Sound analysis with the time left, and Home's card for the first sound analysis, on a real server
/// (<see cref="RealServer"/>; set KIRUNA_SERVICE_CORAL_URL to the URL of <c>.kiruna/scratch-api.sh</c>) while it
/// analyses, in dark and light. Saves analysis-settings-*.png and analysis-home-*.png to CORAL_VIEW_OUT. Returns at once
/// without KIRUNA_SERVICE_CORAL_URL or CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class AnalysisNoticeViewTests
{
    [AvaloniaFact]
    public async Task HomeAndSettingsShowTheAnalysis()
    {
        if (RealServer.Url is null) return;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "analysis-notice");
        var shell = ui.Shell;
        var window = ui.Window(1440, 900);
        var app = Application.Current!;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                shell.Navigate(new SoundAnalysisPageViewModel(shell));
                await Settle(shell);
                await Save(window, dir, $"analysis-settings-{Name(theme)}.png");

                shell.GoHomeCommand.Execute(null);
                await Settle(shell);
                var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
                Assert.Null(home.Error);
                await Save(window, dir, $"analysis-home-{Name(theme)}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }

    private static string Name(ThemeVariant t) => t == ThemeVariant.Light ? "light" : "dark";

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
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
