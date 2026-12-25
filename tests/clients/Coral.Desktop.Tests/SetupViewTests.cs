using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Setup in the app, in a 1040×720 window, dark and light: the sign-in page that offers it, both steps and
/// the server not answering.
/// Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
/// </summary>
[Collection(nameof(Snapshots))]
public class SetupViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task SetupDesign()
    {
        if (RealServer.Url is not { } url || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var ui = await ViewShell.Create(Gpus.Api(Gpus.Status(GpuStateDto.Available, held: 1)), name: "setup-view");
        var shell = ui.Shell;
        var api = shell.Api!;
        AddMusicViewTests.ServeFolders(api);
        shell.SignOut();
        // The coral server is set up: its status answer would undo the drawn not-set-up state.
        shell.SignIn.AskDelay = TimeSpan.FromHours(1);
        var window = ui.Window(1040, 720);
        var typed = $"{url.Host}:{url.Port}";
        try
        {
            foreach (var (theme, t) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
            {
                app.RequestedThemeVariant = theme;

                // The sign-in page: the server isn't set up.
                shell.Setup = null;
                shell.Api = null;
                shell.SignIn.Server = typed;
                shell.SignIn.ServerNeedsSetup = true;
                shell.SignIn.Note = "This server isn’t set up yet.";
                await Save(window, $"signin-needs-setup-{t}.png");

                // Someone else finished the setup meanwhile: back on the sign-in page.
                shell.SignIn.ServerNeedsSetup = false;
                shell.SignIn.Username = "admin";
                shell.SignIn.Note = "This server is set up. Sign in.";
                await Save(window, $"signin-set-up-elsewhere-{t}.png");
                shell.SignIn.Note = null;
                shell.SignIn.Username = "";

                // Step 1.
                var setup = new SetupViewModel(shell, url, typed);
                shell.Setup = setup;
                await Save(window, $"setup-account-{t}.png");
                setup.Username = "my name";
                setup.Password = "secret-password";
                setup.UsernameProblem = true;
                setup.Message = "Username must contain only letters, numbers, dashes, and underscores";
                await Save(window, $"setup-account-error-{t}.png");

                // Step 1, the server stops answering: the username stays, the password is cleared.
                setup.UsernameProblem = false;
                setup.Message = null;
                setup.Password = "";
                setup.Down = true;
                await Save(window, $"setup-unreachable-{t}.png");
                setup.Down = false;

                // Step 2: the server's folders, counting, then a problem at a folder.
                shell.Api = api;
                setup.Step = SetupStep.Music;
                var music = setup.Music!;
                await Save(window, $"setup-music-empty-{t}.png");
                await AddMusicViewTests.Counting(api, music);
                await Save(window, $"setup-music-counting-{t}.png");
                await AddMusicViewTests.Problems(api, music);
                await Save(window, $"setup-music-error-{t}.png");

                // The server stops answering.
                setup.Down = true;
                await Save(window, $"setup-music-unreachable-{t}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
        }
    }

    private static async Task Save(Window window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
    }

    private static async Task Pump(TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(20);
        }
    }
}
