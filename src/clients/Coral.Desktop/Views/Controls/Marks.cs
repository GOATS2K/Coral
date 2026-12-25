using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Coral.Desktop.Views.Controls;

/// <summary>A 20px radio mark (Keep the name): a 1.5px ring; on, an accent ring around an accent dot.</summary>
public sealed class Radio : Control
{
    public static readonly StyledProperty<bool> OnProperty = AvaloniaProperty.Register<Radio, bool>(nameof(On));
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<Radio, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> RingProperty = AvaloniaProperty.Register<Radio, IBrush?>(nameof(Ring));

    static Radio() => AffectsRender<Radio>(OnProperty, AccentProperty, RingProperty);

    public bool On { get => GetValue(OnProperty); set => SetValue(OnProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public IBrush? Ring { get => GetValue(RingProperty); set => SetValue(RingProperty, value); }

    protected override Size MeasureOverride(Size availableSize) => new(20, 20);

    public override void Render(DrawingContext context)
    {
        var c = new Point(10, 10);
        context.DrawEllipse(null, new Pen(On ? Accent : Ring, 1.5), c, 9.25, 9.25);
        if (On) context.DrawEllipse(Accent, null, c, 5, 5);
    }
}

/// <summary>A 20px r5 checkbox mark (Also merge): a 1.5px outline; on, an accent fill with a tick; mixed, the fill with a dash.</summary>
public sealed class Check : Control
{
    public static readonly StyledProperty<bool> OnProperty = AvaloniaProperty.Register<Check, bool>(nameof(On));
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<Check, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> TickProperty = AvaloniaProperty.Register<Check, IBrush?>(nameof(Tick));
    public static readonly StyledProperty<IBrush?> RingProperty = AvaloniaProperty.Register<Check, IBrush?>(nameof(Ring));
    public static readonly StyledProperty<bool> MixedProperty = AvaloniaProperty.Register<Check, bool>(nameof(Mixed));

    static Check() => AffectsRender<Check>(OnProperty, AccentProperty, TickProperty, RingProperty, MixedProperty);

    public bool On { get => GetValue(OnProperty); set => SetValue(OnProperty, value); }
    /// <summary>Half ticked (the tag editor's Compilation, when the files differ).</summary>
    public bool Mixed { get => GetValue(MixedProperty); set => SetValue(MixedProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    public IBrush? Tick { get => GetValue(TickProperty); set => SetValue(TickProperty, value); }
    public IBrush? Ring { get => GetValue(RingProperty); set => SetValue(RingProperty, value); }

    private static readonly Geometry TickPath = Geometry.Parse("M5.5 10.2l3 3 6-6.4");

    protected override Size MeasureOverride(Size availableSize) => new(20, 20);

    public override void Render(DrawingContext context)
    {
        if (Mixed)
        {
            context.DrawRectangle(Accent, null, new RoundedRect(new Rect(0, 0, 20, 20), 5));
            context.DrawLine(new Pen(Tick, 2, lineCap: PenLineCap.Round), new Point(6, 10), new Point(14, 10));
        }
        else if (On)
        {
            context.DrawRectangle(Accent, null, new RoundedRect(new Rect(0, 0, 20, 20), 5));
            context.DrawGeometry(null, new Pen(Tick, 2, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), TickPath);
        }
        else context.DrawRectangle(null, new Pen(Ring, 1.5), new RoundedRect(new Rect(0.75, 0.75, 18.5, 18.5), 4.25));
    }
}
