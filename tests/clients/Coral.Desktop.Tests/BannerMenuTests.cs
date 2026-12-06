using System.Reflection;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Avalonia.Headless;
using Avalonia.VisualTree;
using Avalonia;
using static Coral.Desktop.Tests.FakeHubData;

namespace Coral.Desktop.Tests;

/// <summary>The "can't play audio" banner and its Play on… menu, in a real window.</summary>
[Collection(nameof(Snapshots))]
public class BannerMenuTests
{
    /// <summary>
    /// Linux QA (21557f7a): opened and closed by the mouse, the menu gave focus back to the pill, and that held the banner
    /// for good. Focus without a ring isn't the keyboard: the banner times out as usual.
    /// </summary>
    [AvaloniaFact]
    public async Task TheBannerTimesOutAfterItsMenuIsOpenedAndClosedByMouse()
    {
        var player = new Player(new NoAudioEngine(), Make.Api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(Path.GetTempPath(), "coral-banner-" + Guid.NewGuid())), null) { Api = Make.Api() };
        var hub = new FakeHub { Snapshot = Snapshot([Device(Guid.NewGuid(), "Phone", Coral.Desktop.Api.PlaybackDeviceKind.Phone)], null) };
        var me = Guid.NewGuid();
        await shell.PlayOn.Connect(hub, me);
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        window.Activate();
        try
        {
            player.Play([new QueueItem(Make.Track("A"), null)]);
            Dispatcher.UIThread.RunJobs();
            Assert.True(shell.Toast is { OpensMenu: true });

            window.FindControl<Button>("BannerPill")!.Focus(NavigationMethod.Pointer);
            shell.ToastPillCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var menu = (Flyout)typeof(MainWindow).GetField("_bannerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            Assert.True(menu.IsOpen);
            menu.Hide(); // a click outside
            Dispatcher.UIThread.RunJobs();
            // The closing flyout gives focus back to where it was (the pill), without a ring.
            var pill = window.FindControl<Button>("BannerPill")!;
            pill.Focus(NavigationMethod.Pointer);
            Dispatcher.UIThread.RunJobs();
            Assert.True(pill.IsFocused, $"pill focus: visible={pill.IsEffectivelyVisible} focusable={pill.Focusable} enabled={pill.IsEffectivelyEnabled} focused={window.FocusManager?.GetFocusedElement()}");
            Assert.True(window.FindControl<Border>("ToastPill")!.IsKeyboardFocusWithin);
            Assert.NotNull(shell.Toast);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (shell.Toast is not null && clock.Elapsed < TimeSpan.FromSeconds(7))
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(50);
            }
            Assert.Null(shell.Toast);
        }
        finally
        {
            window.Close();
            await shell.PlayOn.Disconnect();
        }
    }

    /// <summary>Linux QA: Escape from the banner's menu gives focus back to the pill with its ring, and the banner holds.</summary>
    [AvaloniaFact]
    public async Task EscapeFromTheBannerMenuKeepsTheBannerForTheKeyboard()
    {
        var player = new Player(new NoAudioEngine(), Make.Api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(Path.GetTempPath(), "coral-banner-" + Guid.NewGuid())), null) { Api = Make.Api() };
        var hub = new FakeHub { Snapshot = Snapshot([Device(Guid.NewGuid(), "Phone", Coral.Desktop.Api.PlaybackDeviceKind.Phone)], null) };
        await shell.PlayOn.Connect(hub, Guid.NewGuid());
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        window.Activate();
        try
        {
            player.Play([new QueueItem(Make.Track("A"), null)]);
            Dispatcher.UIThread.RunJobs();
            var pill = window.FindControl<Button>("BannerPill")!;
            pill.Focus(NavigationMethod.Tab);
            shell.ToastPillCommand.Execute(null);
            Dispatcher.UIThread.RunJobs();
            var menu = (Flyout)typeof(MainWindow).GetField("_bannerMenu", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(window)!;
            var content = (Control)menu.Content!;
            content.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Escape });
            menu.Hide();
            Dispatcher.UIThread.RunJobs();
            Assert.True(pill.IsFocused);
            Assert.Contains(":focus-visible", pill.Classes);

            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (clock.Elapsed < TimeSpan.FromSeconds(5))
            {
                Dispatcher.UIThread.RunJobs();
                await Task.Delay(50);
            }
            Assert.NotNull(shell.Toast);
        }
        finally
        {
            window.Close();
            await shell.PlayOn.Disconnect();
        }
    }

    /// <summary>
    /// Linux QA: clicking the Play on icon to close its menu left the next click dead (the light-dismiss layer took the
    /// press). Open, close and open again with the mouse.
    /// </summary>
    [AvaloniaFact]
    public async Task ThePlayOnIconOpensClosesAndOpensItsMenuAgain()
    {
        var player = new Player(new FakeEngine(), Make.Api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(Path.GetTempPath(), "coral-icon-" + Guid.NewGuid())), null) { Api = Make.Api() };
        var hub = new FakeHub { Snapshot = Snapshot([Device(Guid.NewGuid(), "Phone", Coral.Desktop.Api.PlaybackDeviceKind.Phone)], null) };
        await shell.PlayOn.Connect(hub, Guid.NewGuid());
        var window = new MainWindow { DataContext = shell, Width = 1440, Height = 900 };
        window.Show();
        window.Activate();
        try
        {
            player.Play([new QueueItem(Make.Track("A"), null)]);
            Dispatcher.UIThread.RunJobs();
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "PlayOnButton");
            var flyout = (Flyout)button.Flyout!;
            var at = button.TranslatePoint(new Avalonia.Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            void Click()
            {
                window.MouseDown(at, Avalonia.Input.MouseButton.Left);
                window.MouseUp(at, Avalonia.Input.MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
            }
            window.MouseMove(at);
            Click();
            Assert.True(flyout.IsOpen, "the first click opens");
            Click();
            Assert.False(flyout.IsOpen, "the second closes");
            Click();
            Assert.True(flyout.IsOpen, "the third opens again");
        }
        finally
        {
            window.Close();
            await shell.PlayOn.Disconnect();
        }
    }

    /// <summary>
    /// Linux QA: with overlay popups a bottom-row tooltip lands on the cursor and took the click meant for the button.
    /// A tooltip shown over a button lets the click through.
    /// </summary>
    [AvaloniaFact]
    public void AClickThroughATooltipReachesTheButton()
    {
        var clicks = 0;
        var button = new Button { Content = "Up next", Width = 120, Height = 40 };
        button.Click += (_, _) => clicks++;
        var tip = new ToolTip { Content = "Up next", Width = 200, Height = 60 };
        ToolTip.SetTip(button, tip);
        var window = new Window { Width = 400, Height = 200, Content = new Panel { Children = { button } } };
        window.Styles.Add((Avalonia.Styling.IStyle)Avalonia.Markup.Xaml.AvaloniaXamlLoader.Load(new Uri("avares://Coral.Desktop/Views/Styles.axaml")));
        window.Show();
        try
        {
            ToolTip.SetIsOpen(button, true);
            Dispatcher.UIThread.RunJobs();
            Assert.True(tip.IsEffectivelyVisible);
            Assert.False(tip.IsHitTestVisible);
            var at = button.TranslatePoint(new Point(60, 20), window)!.Value;
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, clicks);
        }
        finally
        {
            window.Close();
        }
    }
}
