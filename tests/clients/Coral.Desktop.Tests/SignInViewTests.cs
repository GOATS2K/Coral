using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Tests;

/// <summary>
/// The desktop sign-in page in a 1040×720 window, dark and light, with Server set to the coral server and the other
/// fields empty. Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
/// </summary>
[Collection(nameof(Snapshots))]
public class SignInViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task SignInWithOnlyTheServer()
    {
        if (RealServer.Url is not { } url || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var ui = await ViewShell.Create(name: "signin-view");
        var shell = ui.Shell;
        shell.SignOut();
        var window = ui.Window(1040, 720);
        try
        {
            shell.SignIn.Server = url.ToString();
            await Pump(() => false, TimeSpan.FromSeconds(2));
            Assert.False(shell.IsSignedIn);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Save(window, $"signin-{(theme == ThemeVariant.Light ? "light" : "dark")}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
        }
    }

    /// <summary>The server said yes, then refused the local sign-in.</summary>
    [AvaloniaFact]
    public async Task RefusedLocalSignIn()
    {
        if (RealServer.Url is not { } url || Dir is not { Length: > 0 }) return;
        Motion.Override = true;
        var app = Application.Current!;
        var ui = await ViewShell.Create(name: "signin-refused");
        var shell = ui.Shell;
        shell.SignOut();
        shell.SignIn.Handler = new Refuses();
        var window = ui.Window(1040, 720);
        try
        {
            shell.SignIn.Server = url.ToString();
            await Pump(() => shell.SignIn.LocalAvailable, TimeSpan.FromSeconds(5));
            var submit = shell.SignIn.SubmitCommand.ExecuteAsync(null);
            await Pump(() => submit.IsCompleted, TimeSpan.FromSeconds(5));
            Assert.Equal("Enter your username and password", shell.SignIn.Message);
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                await Save(window, $"signin-refused-{(theme == ThemeVariant.Light ? "light" : "dark")}.png");
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
        }
    }

    private sealed class Refuses : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(request.RequestUri!.AbsolutePath == "/api/Auth/status"
                ? new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""{"requiresSetup":false,"isAuthenticated":false,"localSignInAvailable":true,"instanceId":"test"}""", Encoding.UTF8, "application/json"),
                }
                : new HttpResponseMessage(HttpStatusCode.Forbidden)
                {
                    Content = new StringContent("""{"error":"Local sign-in is off"}""", Encoding.UTF8, "application/json"),
                });
    }

    private static async Task Save(Window window, string name)
    {
        Directory.CreateDirectory(Dir!);
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(Dir!, name));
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
