using System.Net;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Theme;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// The desktop sign-in page in a 1040×720 window, dark and light, with Server set to the coral server and the other
/// fields empty. The pictures need KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; those tests return at once without them.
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
            foreach (var fields in new[] { false, true })
            {
                if (fields) shell.SignIn.OtherWayCommand.Execute(null);
                foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
                {
                    app.RequestedThemeVariant = theme;
                    await Save(window, $"signin-{(fields ? "fields-" : "")}{(theme == ThemeVariant.Light ? "light" : "dark")}.png");
                }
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

    /// <summary>The card and the fields take turns: which shows, what screen readers hear, and where the focus goes.</summary>
    [AvaloniaFact]
    public async Task TheCardTakesTheFieldsPlace()
    {
        var ui = await ViewShell.Create(name: "signin-card");
        var page = ui.Shell.SignIn;
        ui.Shell.SignOut();
        page.Handler = new Refuses();
        var window = ui.Window(1040, 720);
        try
        {
            var view = window.GetVisualDescendants().OfType<SignInView>().Single();
            var username = view.FindControl<TextBox>("SignInUsernameBox")!;
            var submit = view.FindControl<Button>("SubmitButton")!;
            var status = ControlAutomationPeer.CreatePeerForElement(view.FindControl<TextBlock>("LocalStatus")!);
            var heard = new List<string?>();
            status.PropertyChanged += (_, e) => { if (e.Property == AutomationElementIdentifiers.NameProperty) heard.Add(status.GetName()); };
            Assert.Equal(AutomationLiveSetting.Polite, status.GetLiveSetting());

            username.Focus();
            page.Server = "127.0.0.1:1";
            Assert.True(username.IsEffectivelyVisible);
            await Pump(() => submit.IsFocused, TimeSpan.FromSeconds(5));
            Assert.True(submit.IsFocused);
            Assert.False(username.IsEffectivelyVisible);
            Assert.Equal(["Sign in available. No password needed on this network."], heard);

            page.OtherWayCommand.Execute(null);
            await Pump(() => username.IsFocused, TimeSpan.FromSeconds(5));
            Assert.True(username.IsFocused);

            page.OtherWayCommand.Execute(null);
            await Pump(() => submit.IsFocused, TimeSpan.FromSeconds(5));
            Assert.True(submit.IsFocused);
            await page.SubmitCommand.ExecuteAsync(null);
            await Pump(() => username.IsFocused, TimeSpan.FromSeconds(5));
            Assert.True(username.IsFocused);
            Assert.True(page.PasswordProblem);

            // Typing an address keeps the focus on Server while the fields and the card change places.
            var server = view.FindControl<TextBox>("ServerBox")!;
            server.Focus();
            page.Server = "127.0.0.1:2";
            await Pump(() => page.IsLocalSignIn, TimeSpan.FromSeconds(5));
            await Pump(() => false, TimeSpan.FromMilliseconds(100));
            Assert.True(page.IsLocalSignIn);
            Assert.True(server.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Typing or pasting in a field before the server answers keeps the fields.</summary>
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TypingKeepsTheFields(bool paste)
    {
        var ui = await ViewShell.Create(name: "signin-typing");
        var page = ui.Shell.SignIn;
        ui.Shell.SignOut();
        page.Handler = new Refuses();
        var window = ui.Window(1040, 720);
        try
        {
            var username = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "SignInUsernameBox");
            username.Focus();
            page.Server = "127.0.0.1:1";
            if (paste)
            {
                await window.Clipboard!.SetTextAsync("jp");
                username.Paste();
            }
            else window.KeyTextInput("jp");
            await Pump(() => page.LocalAvailable, TimeSpan.FromSeconds(5));
            Assert.True(page.LocalAvailable);
            Assert.False(page.IsLocalSignIn);
            Assert.Equal("jp", page.Username);
            Assert.True(username.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Enter held down on Sign out repeats on the sign-in page, where Sign in is the default button.</summary>
    [AvaloniaFact]
    public async Task AHeldEnterSignsNothingIn()
    {
        var ui = await ViewShell.Create(name: "signin-held");
        var page = ui.Shell.SignIn;
        var handler = new Refuses();
        page.Handler = handler;
        page.AskDelay = TimeSpan.Zero;
        var window = ui.Window(1040, 720);
        try
        {
            page.Server = "127.0.0.1:1";
            // Down on the signed-in window; the sign-in page then takes over with the key still held.
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            ui.Shell.SignOut();
            await Pump(() => page.SubmitCommand.CanExecute(null), TimeSpan.FromSeconds(5));
            Assert.True(page.IsLocalSignIn);
            for (var i = 0; i < 5; i++) window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            Assert.Equal(0, handler.LocalCalls);

            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, null);
            await Pump(() => handler.LocalCalls > 0, TimeSpan.FromSeconds(5));
            Assert.Equal(1, handler.LocalCalls);
        }
        finally
        {
            window.Close();
        }
    }

    private sealed class Refuses : HttpMessageHandler
    {
        public int LocalCalls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var status = request.RequestUri!.AbsolutePath == "/api/Auth/status";
            if (!status) LocalCalls++;
            var body = status
                ? """{"requiresSetup":false,"isAuthenticated":false,"localSignInAvailable":true,"instanceId":"test"}"""
                : """{"error":"Local sign-in is off"}""";
            return Task.FromResult(new HttpResponseMessage(status ? HttpStatusCode.OK : HttpStatusCode.Forbidden)
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            });
        }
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
