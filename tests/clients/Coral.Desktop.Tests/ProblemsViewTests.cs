using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// What Coral shows after an error, on the coral server's real music, in dark and light. Saves problems-*.png to
/// CORAL_VIEW_OUT. Returns at once without KIRUNA_SERVICE_CORAL_URL or CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class ProblemsViewTests
{
    [AvaloniaFact]
    public async Task ErrorsAndTheStartAfterACrash()
    {
        if (RealServer.Url is null || Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        Motion.Override = true;
        var app = Application.Current!;
        var before = app.RequestedThemeVariant;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "problems");
        var shell = ui.Shell;
        var window = ui.Window(1280, 800);
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, 20);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            await Pump(() => false, 2);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                var t = theme == ThemeVariant.Dark ? "dark" : "light";
                shell.ShowToast(Problems.ClosedToast(() => { }));
                await Save(window, dir, $"problems-closed-toast-{t}");
                shell.ShowToast(Problems.SettingsToast(() => { }));
                await Save(window, dir, $"problems-settings-{t}");
                shell.Toast = null;
                shell.Modal = new ClosedUnexpectedlyDialog(() => { });
                await Save(window, dir, $"problems-closed-dialog-{t}");
                shell.Modal = null;
            }

            home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson).OpenCommand.Execute(null);
            await Pump(() => shell.CurrentPage is AlbumPageViewModel { IsLoading: false, Extras.IsCompleted: true }, 20);
            var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            ui.Player.Play(album.Tracks.Select(r => new QueueItem(r.Track, null)).ToList());
            await Pump(() => false, 2);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                shell.HoverToast(true);
                shell.ShowToast(Problems.ErrorToast(() => { }));
                await Save(window, dir, $"problems-error-{(theme == ThemeVariant.Dark ? "dark" : "light")}");
            }
            shell.HoverToast(false);

            // Signed out: the toast shows on the sign-in page too.
            shell.Api = null;
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                shell.HoverToast(true);
                shell.ShowToast(Problems.ErrorToast(() => { }));
                await Save(window, dir, $"problems-error-signed-out-{(theme == ThemeVariant.Dark ? "dark" : "light")}");
            }
        }
        finally
        {
            window.Close();
            app.RequestedThemeVariant = before;
            Motion.Override = null;
        }
    }

    private static async Task Save(Window window, string dir, string name)
    {
        await Pump(() => false, 0.6);
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }

    private static async Task Pump(Func<bool> until, double seconds)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(seconds);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
