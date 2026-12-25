using System.Runtime.ExceptionServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

/// <summary>
/// Gets a window going again after an error. An exception in a layout or a Render leaves Avalonia 11 waiting for a pass
/// that never comes (LayoutManager._queued, Compositor._nextCommit): the app runs, but the window stays as it was. Doing
/// both passes by hand clears that. On the window's thread.
/// </summary>
internal static class WindowRepair
{
    /// <summary>What failed can work a moment later, once the page has its data. The window doesn't move while it waits.</summary>
    private const int Attempts = 5;
    private static readonly TimeSpan Between = TimeSpan.FromMilliseconds(250);

    private static bool _running;

    /// <summary>Repairs the windows after the work that is waiting now, so a burst of errors gets one repair.</summary>
    public static void Start(Func<IReadOnlyList<Window>> windows)
    {
        if (_running) return;
        _running = true;
        Dispatcher.UIThread.Post(() => Run(windows).Forget());
    }

    private static async Task Run(Func<IReadOnlyList<Window>> windows)
    {
        try
        {
            for (var attempt = 1; Draw(windows()) is { } error; attempt++)
            {
                ErrorNet.Log("the window can't be drawn", error);
                if (attempt == Attempts)
                {
                    GiveUp(error);
                    return;
                }
                await Task.Delay(Between);
            }
        }
        finally
        {
            _running = false;
        }
    }

    /// <returns>What stopped it.</returns>
    private static Exception? Draw(IReadOnlyList<Window> windows)
    {
        try
        {
            foreach (var window in windows.Where(w => w.IsVisible))
            {
                window.UpdateLayout();
                // As when the system asks for a new picture: Avalonia has no public call for it.
                window.PlatformImpl?.Paint?.Invoke(new Rect(window.ClientSize));
            }
            return null;
        }
        catch (Exception e)
        {
            return e;
        }
    }

    /// <summary>A window that never changes again is of no use: Coral ends, and its next start says so.</summary>
    private static void GiveUp(Exception error)
    {
        Console.Error.WriteLine("[Coral] the window can't be drawn any more: ending");
        ErrorNet.Closing();
        Dispatcher.UIThread.Post(() => ExceptionDispatchInfo.Throw(error));
    }
}
