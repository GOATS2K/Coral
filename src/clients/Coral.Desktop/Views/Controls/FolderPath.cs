using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A folder's path. When it is too long its start is cut, and a long name of the folder itself wraps: it can always be
/// read. The whole path is the tooltip, and what screen readers say.
/// </summary>
public sealed class FolderPath : Panel
{
    public static readonly StyledProperty<string> PathProperty = AvaloniaProperty.Register<FolderPath, string>(nameof(Path), "");
    public string Path { get => GetValue(PathProperty); set => SetValue(PathProperty, value); }

    /// <summary>Room for the dots, when the name takes the whole width.</summary>
    private const double Dots = 24;

    private readonly TextBlock _above = new() { TextTrimming = TextTrimming.LeadingCharacterEllipsis };
    private readonly TextBlock _name = new() { TextWrapping = TextWrapping.Wrap };

    public FolderPath()
    {
        Children.AddRange([_above, _name]);
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Content);
        foreach (var part in new[] { _above, _name }) AutomationProperties.SetAccessibilityView(part, AccessibilityView.Raw);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != PathProperty) return;
        var parts = AddMusicWizard.Split(Path);
        _above.Text = parts.Above;
        _name.Text = parts.Name;
        ToolTip.SetTip(this, Path);
        AutomationProperties.SetName(this, Path);
    }

    protected override Size MeasureOverride(Size available)
    {
        _above.Measure(Size.Infinity);
        var least = Math.Min(Dots, _above.DesiredSize.Width);
        _name.Measure(new Size(Math.Max(0, available.Width - least), available.Height));
        _above.Measure(new Size(Math.Max(least, available.Width - _name.DesiredSize.Width), available.Height));
        return new Size(Math.Min(available.Width, _above.DesiredSize.Width + _name.DesiredSize.Width),
            Math.Max(_above.DesiredSize.Height, _name.DesiredSize.Height));
    }

    protected override Size ArrangeOverride(Size final)
    {
        var above = Math.Min(_above.DesiredSize.Width, Math.Max(0, final.Width - _name.DesiredSize.Width));
        _above.Arrange(new Rect(0, 0, above, final.Height));
        _name.Arrange(new Rect(above, 0, Math.Max(0, final.Width - above), final.Height));
        return final;
    }
}
