using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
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

    private static void DoubleClick(Window window, Point at)
    {
        for (var i = 0; i < 2; i++)
        {
            window.MouseDown(at, MouseButton.Left);
            window.MouseUp(at, MouseButton.Left);
        }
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
            DoubleClick(window, at);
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
    public void ThePagesBeforeTheApp(Type view)
    {
        var window = new Window { Content = Activator.CreateInstance(view), Width = 1000, Height = 700 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            DoubleClick(window, new Point(500, 20));
            Assert.Equal(WindowState.Maximized, window.WindowState);
        }
        finally
        {
            window.Close();
        }
    }
}
