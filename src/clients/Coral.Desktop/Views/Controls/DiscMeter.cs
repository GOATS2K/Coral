using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// The CD that is about to be burned. The music fills it from the inside out as on a real disc: its area is the time, with a
/// thin gap between the tracks. What is written already has the full accent. While it burns, the disc's shine turns.
/// </summary>
public sealed class DiscMeter : Control
{
    // A CD in millimetres: the hole, the clear ring, where the music begins and ends, the edge
    private const double Hole = 7.5, Hub = 21, Inner = 25, Outer = 58, Edge = 60;

    public static readonly StyledProperty<IReadOnlyList<double>?> EndsProperty = AvaloniaProperty.Register<DiscMeter, IReadOnlyList<double>?>(nameof(Ends));
    public static readonly StyledProperty<double> BurnedProperty = AvaloniaProperty.Register<DiscMeter, double>(nameof(Burned));
    public static readonly StyledProperty<bool> TurnsProperty = AvaloniaProperty.Register<DiscMeter, bool>(nameof(Turns));
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<DiscMeter, IBrush?>(nameof(Accent));
    public static readonly StyledProperty<IBrush?> GroundProperty = AvaloniaProperty.Register<DiscMeter, IBrush?>(nameof(Ground));
    public static readonly StyledProperty<IBrush?> MetalProperty = AvaloniaProperty.Register<DiscMeter, IBrush?>(nameof(Metal));

    static DiscMeter() => AffectsRender<DiscMeter>(EndsProperty, BurnedProperty, TurnsProperty, AccentProperty, GroundProperty, MetalProperty);

    /// <summary>Where each track ends, 0...1 of the CD.</summary>
    public IReadOnlyList<double>? Ends { get => GetValue(EndsProperty); set => SetValue(EndsProperty, value); }
    /// <summary>How much of the CD is written, 0...1.</summary>
    public double Burned { get => GetValue(BurnedProperty); set => SetValue(BurnedProperty, value); }
    public bool Turns { get => GetValue(TurnsProperty); set => SetValue(TurnsProperty, value); }
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    /// <summary>What shows through the hole.</summary>
    public IBrush? Ground { get => GetValue(GroundProperty); set => SetValue(GroundProperty, value); }
    public IBrush? Metal { get => GetValue(MetalProperty); set => SetValue(MetalProperty, value); }

    private double _angle = 30;
    private TimeSpan? _last;
    private bool _asked;

    /// <summary>The spiral takes the same length for each second, so the area grows evenly and the rings get thinner.</summary>
    private static double Radius(double done) => Math.Sqrt(Inner * Inner + Math.Clamp(done, 0, 1) * (Outer * Outer - Inner * Inner));

    public override void Render(DrawingContext context)
    {
        var size = Math.Min(Bounds.Width, Bounds.Height);
        if (size <= 0) return;
        var k = size / 2 / Edge;
        var centre = new Point(Bounds.Width / 2, Bounds.Height / 2);

        context.DrawGeometry(Metal, null, Ring(Hole, Edge));
        if (Accent is { } accent && Ends is { Count: > 0 } ends)
        {
            var from = 0.0;
            foreach (var end in ends)
            {
                var (a, b) = (Radius(from) + 0.35, Radius(end));
                using (context.PushOpacity(0.35)) context.DrawGeometry(accent, null, Ring(a, b));
                if (Burned > from) context.DrawGeometry(accent, null, Ring(a, Math.Max(a, Radius(Math.Min(end, Burned)))));
                from = end;
            }
        }
        context.DrawGeometry(Shine(), null, Ring(Hub, Edge));
        var line = new Pen(new SolidColorBrush(Colors.White, 0.22), Math.Max(1, k * 0.4));
        foreach (var r in new[] { Hole, Hub, Edge }) context.DrawEllipse(null, line, centre, r * k, r * k);
        if (Turns) Ask();
        return;

        Geometry Ring(double inner, double outer) => new CombinedGeometry(GeometryCombineMode.Exclude, Circle(outer), Circle(inner));
        EllipseGeometry Circle(double r) => new() { Center = centre, RadiusX = r * k, RadiusY = r * k };
    }

    /// <summary>Two bands of light across the disc, as from a lamp.</summary>
    private ConicGradientBrush Shine() => new()
    {
        Angle = _angle,
        GradientStops =
        [
            Light(0, 0), Light(0.06, 0.30), Light(0.13, 0.04), Light(0.25, 0), Light(0.42, 0), Light(0.5, 0),
            Light(0.56, 0.24), Light(0.62, 0.05), Light(0.75, 0), Light(1, 0),
        ],
    };

    private static GradientStop Light(double at, double opacity) => new(Color.FromArgb((byte)(opacity * 255), 255, 255, 255), at);

    private void Ask()
    {
        if (_asked || TopLevel.GetTopLevel(this) is not { } top) return;
        _asked = true;
        top.RequestAnimationFrame(now =>
        {
            _asked = false;
            if (_last is { } last) _angle = (_angle + (now - last).TotalSeconds * 40) % 360;
            _last = Turns ? now : null;
            InvalidateVisual();
        });
    }
}
