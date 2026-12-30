using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// The Tracks page's tools: Find, the chips, then Play and Shuffle at the right end, 16 apart. When they don't fit on
/// one line, the chips get their own line below, 16 down.
/// </summary>
public sealed class ToolsRow : Panel
{
    private const double Gap = 16;

    private bool Fits(double width) => Children.Sum(c => c.DesiredSize.Width) + 2 * Gap <= width;

    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children) child.Measure(Size.Infinity);
        var first = Children.Max(c => c.DesiredSize.Height);
        if (Fits(availableSize.Width)) return new Size(availableSize.Width, first);
        Children[1].Measure(availableSize); // wraps
        return new Size(availableSize.Width, first + Gap + Children[1].DesiredSize.Height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var (find, chips, play) = (Children[0], Children[1], Children[2]);
        var line = Math.Max(find.DesiredSize.Height, play.DesiredSize.Height);
        var below = finalSize.Height > line + Gap;
        find.Arrange(new Rect(0, 0, find.DesiredSize.Width, line));
        play.Arrange(new Rect(finalSize.Width - play.DesiredSize.Width, 0, play.DesiredSize.Width, line));
        chips.Arrange(below ? new Rect(0, line + Gap, finalSize.Width, chips.DesiredSize.Height)
            : new Rect(find.DesiredSize.Width + Gap, 0, chips.DesiredSize.Width, line));
        return finalSize;
    }
}
