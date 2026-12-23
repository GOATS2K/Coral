using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Three children in a row: left, middle, right. The middle one is always in the centre, <see cref="Middle"/> wide, or
/// less when the sides would get under <see cref="Side"/>. The sides share the rest equally, whatever they hold. (A Grid
/// with a capped star column gave a long text on the left more room than the right side, and the middle moved.)
/// </summary>
public sealed class CentredRow : Panel
{
    public static readonly StyledProperty<double> MiddleProperty = AvaloniaProperty.Register<CentredRow, double>(nameof(Middle));
    public static readonly StyledProperty<double> SideProperty = AvaloniaProperty.Register<CentredRow, double>(nameof(Side));

    static CentredRow() => AffectsMeasure<CentredRow>(MiddleProperty, SideProperty);

    public double Middle { get => GetValue(MiddleProperty); set => SetValue(MiddleProperty, value); }
    public double Side { get => GetValue(SideProperty); set => SetValue(SideProperty, value); }

    private double MiddleOf(double width) => Math.Max(0, Math.Min(Middle, width - 2 * Side));

    protected override Size MeasureOverride(Size available)
    {
        var width = double.IsInfinity(available.Width) ? Middle + 2 * Side : available.Width;
        var middle = MiddleOf(width);
        var side = Math.Max(0, (width - middle) / 2);
        var height = 0.0;
        for (var i = 0; i < Children.Count; i++)
        {
            Children[i].Measure(new Size(i == 1 ? middle : side, available.Height));
            height = Math.Max(height, Children[i].DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size final)
    {
        var middle = MiddleOf(final.Width);
        var side = Math.Max(0, (final.Width - middle) / 2);
        for (var i = 0; i < Children.Count; i++)
            Children[i].Arrange(i switch
            {
                0 => new Rect(0, 0, side, final.Height),
                1 => new Rect(side, 0, middle, final.Height),
                _ => new Rect(side + middle, 0, side, final.Height),
            });
        return final;
    }
}
