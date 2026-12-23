using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>The title bar's double-click zooms the window, in the app and on the pages before it.</summary>
[Collection(nameof(Snapshots))]
public class WindowDragTests : IDisposable
{
    public WindowDragTests() => Chrome.ForceMac = true;

    public void Dispose() => Chrome.ForceMac = false;

    /// <summary>
    /// The second press of a double-click, on whatever is under the pointer. There is nothing under it until the
    /// window has been drawn once, so this waits for that.
    /// </summary>
    private static async Task DoubleClick(Window window, Point at)
    {
        await ServerModeViewTests.Pump(() => window.InputHitTest(at) is not null, TimeSpan.FromSeconds(10));
        var hit = Assert.IsAssignableFrom<Interactive>(window.InputHitTest(at));
        var pressed = new PointerPointProperties(RawInputModifiers.LeftMouseButton, PointerUpdateKind.LeftButtonPressed);
        hit.RaiseEvent(new PointerPressedEventArgs(hit, new Pointer(Pointer.GetNextFreeId(), PointerType.Mouse, true), window, at, 0, pressed, KeyModifiers.None, 2));
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public async Task TheMainWindowsTopBar()
    {
        var ui = await ViewShell.Create();
        var window = ui.Window();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var bar = window.FindControl<Border>("TopBar")!;
            var at = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, 6), window)!.Value;
            await DoubleClick(window, at);
            Assert.Equal(WindowState.Maximized, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(typeof(WelcomeView))]
    [InlineData(typeof(SignInView))]
    [InlineData(typeof(SetupView))]
    public async Task ThePagesBeforeTheApp(Type view)
    {
        var window = new Window { Content = Activator.CreateInstance(view), Width = 1000, Height = 700 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            await DoubleClick(window, new Point(500, 20));
            Assert.Equal(WindowState.Maximized, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    }
}
