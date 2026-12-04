using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Coral.Desktop.Views.Controls;

/// <summary>The boards' dot grid: two 20px lattices of .5px dots, the second offset by 10px.</summary>
public sealed class DotGrid : Control
{
    public static readonly StyledProperty<IBrush?> DotAProperty = AvaloniaProperty.Register<DotGrid, IBrush?>(nameof(DotA));
    public static readonly StyledProperty<IBrush?> DotBProperty = AvaloniaProperty.Register<DotGrid, IBrush?>(nameof(DotB));

    static DotGrid()
    {
        AffectsRender<DotGrid>(DotAProperty, DotBProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<DotGrid>(false);
    }

    public IBrush? DotA { get => GetValue(DotAProperty); set => SetValue(DotAProperty, value); }
    public IBrush? DotB { get => GetValue(DotBProperty); set => SetValue(DotBProperty, value); }

    public override void Render(DrawingContext context)
    {
        const double size = 20, r = 0.5;
        for (var y = 0d; y < Bounds.Height + size; y += size)
            for (var x = 0d; x < Bounds.Width + size; x += size)
            {
                if (DotA is { } a) context.DrawEllipse(a, null, new Point(x, y), r, r);
                if (DotB is { } b) context.DrawEllipse(b, null, new Point(x + size / 2, y + size / 2), r, r);
            }
    }
}
