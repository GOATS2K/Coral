using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A horizontal row that never grows past its width: each child gets what's left, so the one that reaches the edge
/// trims (its text has TextTrimming) and the ones after it get no room. The player bar's artist line of separate links.
/// </summary>
public sealed class TrimRow : Panel
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double used = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(Math.Max(0, availableSize.Width - used), availableSize.Height));
            used += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(Math.Min(used, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        foreach (var child in Children)
        {
            var w = Math.Min(child.DesiredSize.Width, Math.Max(0, finalSize.Width - x));
            child.Arrange(new Rect(x, 0, w, finalSize.Height));
            x += w;
        }
        return finalSize;
    }
}
