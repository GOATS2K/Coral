using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Enter while setup shows belongs to setup: the hidden sign-in page's default button must not run Submit, which would
/// open a new step 1 and drop what the user typed.
/// </summary>
[Collection(nameof(Snapshots))]
public class SetupEnterTests
{
    [AvaloniaTheory]
    [InlineData(SetupStep.Account)]
    [InlineData(SetupStep.Music)]
    public async Task EnterDoesNotRestartSetup(SetupStep step)
    {
        var ui = await ViewShell.Create(name: "setup-enter");
        var shell = ui.Shell;
        var api = shell.Api!;
        shell.SignOut();
        shell.SignIn.AskDelay = TimeSpan.FromHours(1);
        // The sign-in page as setup leaves it: the server needs setup, so its button is enabled.
        shell.SignIn.Server = "127.0.0.1:1";
        shell.SignIn.ServerNeedsSetup = true;
        shell.StartSetup(new Uri("http://127.0.0.1:1/"), "127.0.0.1:1", "me", "");
        var setup = shell.Setup!;
        setup.RetryEvery = TimeSpan.FromHours(1);
        if (step == SetupStep.Music)
        {
            // Step 2 sits over a signed-in shell.
            shell.Api = api;
            setup.Step = SetupStep.Music;
        }
        var window = ui.Window(1040, 720);
        window.Activate();
        try
        {
            await Settle();
            var box = window.GetVisualDescendants().OfType<TextBox>()
                .First(t => t.IsEffectivelyVisible && (step == SetupStep.Account ? t.Name == "UsernameBox" : t.Watermark == "Choose a folder, or type its path"));
            box.Focus();
            await Settle();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            window.KeyRelease(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await Settle();

            Assert.Same(setup, shell.Setup);
            Assert.Equal(step, setup.Step);
            Assert.Equal("me", setup.Username);

            // Control: on the sign-in page itself, Enter runs its button (Set up opens step 1).
            shell.Api = null;
            shell.Setup = null;
            await Settle();
            var server = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ServerBox");
            server.Focus();
            await Settle();
            window.KeyPress(Key.Enter, RawInputModifiers.None, PhysicalKey.Enter, "\r");
            await Settle();
            Assert.NotNull(shell.Setup);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task Step1FocusesUsername()
    {
        var ui = await ViewShell.Create(name: "setup-focus");
        var shell = ui.Shell;
        shell.SignOut();
        shell.SignIn.AskDelay = TimeSpan.FromHours(1);
        var window = ui.Window(1040, 720);
        window.Activate();
        try
        {
            await Settle();
            // Setup opens after the window started, as Set up does.
            shell.StartSetup(new Uri("http://127.0.0.1:1/"), "127.0.0.1:1", "", "");
            await Settle();
            var box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "UsernameBox");
            Assert.True(box.IsFocused);

            // Again after Change server and Set up.
            shell.Setup!.ChangeServerCommand.Execute(null);
            await Settle();
            window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "ServerBox").Focus();
            shell.StartSetup(new Uri("http://127.0.0.1:1/"), "127.0.0.1:1", "", "");
            await Settle();
            box = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "UsernameBox");
            Assert.True(box.IsFocused);
        }
        finally
        {
            window.Close();
        }
    }

    private static async Task Settle()
    {
        for (var i = 0; i < 10; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        }
    }
}
