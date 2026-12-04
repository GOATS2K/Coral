using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views.Controls;

/// <summary>Lays its child out as a square as wide as the space it gets (card art).</summary>
public sealed class Square : Decorator
{
    protected override Size MeasureOverride(Size availableSize)
    {
        var w = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        Child?.Measure(new Size(w, w));
        return new Size(w, w);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var w = finalSize.Width;
        Child?.Arrange(new Rect(0, 0, w, w));
        return new Size(w, w);
    }
}
