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
/// Home with its "Not played yet" row on the kiruna <c>coral</c> server (<see cref="RealServer"/>), in dark and light.
/// Saves home-not-played-dark.png and home-not-played-light.png to CORAL_VIEW_OUT. Returns at once without
/// KIRUNA_SERVICE_CORAL_URL or CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class NotPlayedYetViewTests
{
    [AvaloniaFact]
    public async Task HomeShowsTheRowAfterNewToYou()
    {
        if (RealServer.Url is null) return;
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "not-played");
        var shell = ui.Shell;
        var window = ui.Window(1440, 1700);
        var app = Application.Current!;
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            Assert.Null(home.Error);
            var titles = home.Sections.Select(s => s.Title).ToList();
            Assert.Contains("Not played yet", titles);
            Assert.Equal(titles.IndexOf("New to you") + 1, titles.IndexOf("Not played yet"));
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Save(window, dir, $"home-not-played-{Name(theme)}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
            Motion.Override = null;
        }
    }

    /// <summary>
    /// How long Home takes on the coral server: navigate to Home until it has loaded, 10 times after one warm-up, and
    /// print the median. For the PR's before/after numbers; prints nothing without KIRUNA_SERVICE_CORAL_URL.
    /// </summary>
    [AvaloniaFact]
    public async Task HomeLoadTime()
    {
        if (RealServer.Url is null) return;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "home-time");
        var times = new List<double>();
        for (var i = 0; i < 11; i++)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await Pump(() => !home.IsLoading, TimeSpan.FromSeconds(20));
            watch.Stop();
            Assert.Null(home.Error);
            if (i > 0) times.Add(watch.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        Console.WriteLine($"[home-time] median {times[times.Count / 2]:F1} ms, min {times[0]:F1}, max {times[^1]:F1}");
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
        await Pump(() => false, TimeSpan.FromSeconds(1.5));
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
