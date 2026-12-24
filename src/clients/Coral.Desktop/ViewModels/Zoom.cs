using Avalonia;
using Avalonia.Input;

namespace Coral.Desktop.ViewModels;

public enum ZoomAction { In, Out, Reset }

/// <summary>
/// Zoom, as in a browser: Ctrl + and Ctrl − (⌘ on the Mac) step through <see cref="ZoomSteps"/>, Ctrl 0 goes back to
/// 100 %. The chosen step is saved. The step in use is at most the largest whose 768×640 layout fits the window's
/// screen (<see cref="MaxZoom"/>), so on a smaller screen the saved choice waits for the larger one.
/// </summary>
public sealed partial class ShellViewModel
{
    public static readonly double[] ZoomSteps = [0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2];

    /// <summary>The app's smallest layout, in its own units at 100 %. The window's minimum is this times the zoom.</summary>
    public static readonly Size SmallestLayout = new(768, 640);

    /// <summary>The step the user chose (saved).</summary>
    public double Zoom => Prefs.Zoom is { } z && ZoomSteps.Contains(z) ? z : 1;

    private double _maxZoom = ZoomSteps[^1];

    /// <summary>The largest step the window's screen holds (never under 100 %). Set by the main window.</summary>
    public double MaxZoom
    {
        get => _maxZoom;
        set
        {
            var max = Math.Max(1, value);
            if (max == _maxZoom) return;
            _maxZoom = max;
            ApplyZoom();
        }
    }

    /// <summary>The step in use: the chosen one, or the largest the screen holds when that is smaller.</summary>
    public double ShownZoom => Math.Min(Zoom, MaxZoom);

    /// <summary>
    /// The largest step whose smallest layout fits <paramref name="room"/> (the screen's work area less the window's
    /// frame, in the app's units at 100 %); 1 when not even 100 % fits.
    /// </summary>
    public static double LargestZoom(Size room) => LargestZoom(room, SmallestLayout);

    /// <summary>The same for a window whose layout is <paramref name="layout"/> at 100 % (the mini player's 320×456).</summary>
    public static double LargestZoom(Size room, Size layout) =>
        ZoomSteps.Where(z => z >= 1 && layout.Width * z <= room.Width && layout.Height * z <= room.Height).DefaultIfEmpty(1).Max();

    public void ZoomIn()
    {
        var next = ZoomSteps.FirstOrDefault(z => z > ShownZoom);
        if (next == 0) ZoomToast(ShownZoom);
        else if (next > MaxZoom) ShowToast(new ToastViewModel(null, $"{Percent(ShownZoom)}. That is the most this screen can hold.", null));
        else ChooseZoom(next);
    }

    public void ZoomOut()
    {
        var previous = ZoomSteps.LastOrDefault(z => z < ShownZoom);
        if (previous == 0) ZoomToast(ShownZoom);
        else ChooseZoom(previous);
    }

    public void ResetZoom() => ChooseZoom(1);

    private void ChooseZoom(double zoom)
    {
        if (zoom != Zoom) SavePrefs(Prefs with { Zoom = zoom == 1 ? null : zoom });
        ApplyZoom();
        ZoomToast(ShownZoom);
    }

    private void ZoomToast(double zoom) => ShowToast(new ToastViewModel(null, Percent(zoom), null));

    private static string Percent(double zoom) => $"{Math.Round(zoom * 100)} %";

    /// <summary>The main window passes it on to the views (<see cref="Views.Zoom"/>).</summary>
    private void ApplyZoom() => OnPropertyChanged(nameof(ShownZoom));

    /// <summary>
    /// The zoom keys: Ctrl (⌘ on the Mac), with or without Shift, and +, − or 0, from the main keys or the number pad.
    /// The symbol covers keyboards where + needs Shift or has a key of its own. No text field uses these keys. With Alt
    /// or the Windows key they stay with the system's magnifiers (Win +, ⌥⌘ = on the Mac, Super Alt = in GNOME).
    /// </summary>
    public static ZoomAction? ZoomKey(Key key, string? symbol, KeyModifiers modifiers)
    {
        // A key an input method takes (Windows: VK_PROCESSKEY) belongs to the text being composed.
        if (key == Key.ImeProcessed || (modifiers & ~KeyModifiers.Shift) != QuickSearchModifier) return null;
        if (key is Key.OemPlus or Key.Add || symbol is "+" or "=") return ZoomAction.In;
        if (key is Key.OemMinus or Key.Subtract || symbol is "-") return ZoomAction.Out;
        if (key is Key.D0 or Key.NumPad0 || symbol is "0") return ZoomAction.Reset;
        return null;
    }

    public bool HandleZoomKey(Key key, string? symbol, KeyModifiers modifiers)
    {
        switch (ZoomKey(key, symbol, modifiers))
        {
            case ZoomAction.In: ZoomIn(); return true;
            case ZoomAction.Out: ZoomOut(); return true;
            case ZoomAction.Reset: ResetZoom(); return true;
            default: return false;
        }
    }
}
