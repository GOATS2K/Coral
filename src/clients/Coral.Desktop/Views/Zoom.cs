using System.ComponentModel;
using Avalonia.Media;

namespace Coral.Desktop.Views;

/// <summary>
/// The zoom in use (1 is 100 %), for the views: each window's content sits in a LayoutTransformControl bound to
/// <see cref="Transform"/>, and popups follow their anchor (<c>Popup.InheritsTransform</c>, turned on in Styles.axaml).
/// Covers, washes and popup offsets read <see cref="Value"/>. <see cref="ViewModels.ShellViewModel"/> owns the choice
/// and the main window sets it here. UI thread only.
/// </summary>
public sealed class Zoom : INotifyPropertyChanged
{
    public static Zoom Shared { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public double Value { get; private set; } = 1;

    /// <summary>A new transform for each value, so the LayoutTransformControl lays out again.</summary>
    public ScaleTransform Transform { get; private set; } = new(1, 1);

    /// <summary>Device pixels per unit of the app inside a zoomed window: the display's scale times the zoom.</summary>
    public static double PixelsPerUnit(Avalonia.Visual visual) => (Avalonia.Controls.TopLevel.GetTopLevel(visual)?.RenderScaling ?? 1) * Shared.Value;

    internal void Set(double value)
    {
        if (value == Value) return;
        Value = value;
        Transform = new ScaleTransform(value, value);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Value)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Transform)));
    }
}
