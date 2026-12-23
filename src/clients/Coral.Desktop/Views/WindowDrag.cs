using Avalonia.Controls;
using Avalonia.Input;

namespace Coral.Desktop.Views;

/// <summary>
/// Parts of the window that act as its title bar: a drag moves the window, and on Windows and macOS a double-click
/// zooms it, or puts it back. Linux draws its own title bar.
/// </summary>
internal static class WindowDrag
{
    public static void Attach(Control handle) => handle.PointerPressed += OnPressed;

    private static void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        // Not on a button or a field inside the bar
        if (e.Source is not (Panel or Border or TextBlock or Image)) return;
        if (sender is not Control handle || TopLevel.GetTopLevel(handle) is not Window window) return;
        if (!e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;
        e.Handled = true; // one drag area can sit inside another, and two zooms cancel out
        if (e.ClickCount == 2 && (Chrome.Windows || Chrome.Mac))
        {
            Zoom(window);
            return;
        }
        window.BeginMoveDrag(e);
    }

    internal static void Zoom(Window window)
    {
        if (window.WindowState == WindowState.FullScreen) return;
        window.WindowState = window.WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }
}
