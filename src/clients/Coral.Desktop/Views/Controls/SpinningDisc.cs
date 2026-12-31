using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A flat silver CD with its rainbow. It turns as the drive turns it: faster at a higher speed,
/// slower towards the edge. While it is written a glow pulses under it, and what is written is darker, as on a real CD-R.
/// </summary>
public sealed class SpinningDisc : Control
{
    // A CD in millimetres: the hole, the clear ring, where the music begins and ends, the edge
    private const double Hole = 7.5, Clear = 17, Inner = 23, Outer = 58, Edge = 60;
    /// <summary>How far the glow reaches.</summary>
    private const double Halo = 84;
    /// <summary>A CD at 1x where the music begins: 500 turns a minute, shown 60 times slower. The real speed would only flicker.</summary>
    private const double TurnsPerSecond = 500 / 60.0 / 60;
    private const double PulseSeconds = 1.8;

    public static readonly StyledProperty<double> WrittenProperty = AvaloniaProperty.Register<SpinningDisc, double>(nameof(Written));
    public static readonly StyledProperty<bool> TurnsProperty = AvaloniaProperty.Register<SpinningDisc, bool>(nameof(Turns));
    public static readonly StyledProperty<bool> WritesProperty = AvaloniaProperty.Register<SpinningDisc, bool>(nameof(Writes));

    public static readonly StyledProperty<double> SpeedProperty = AvaloniaProperty.Register<SpinningDisc, double>(nameof(Speed), 10);
    public static readonly StyledProperty<IBrush?> AccentProperty = AvaloniaProperty.Register<SpinningDisc, IBrush?>(nameof(Accent));

    static SpinningDisc() => AffectsRender<SpinningDisc>(WrittenProperty, TurnsProperty, WritesProperty, SpeedProperty, AccentProperty);

    /// <summary>How much of the CD is written, 0...1.</summary>
    public double Written { get => GetValue(WrittenProperty); set => SetValue(WrittenProperty, value); }
    public bool Turns { get => GetValue(TurnsProperty); set => SetValue(TurnsProperty, value); }
    /// <summary>The drive's, as in "10x".</summary>
    public double Speed { get => GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }
    /// <summary>The glow's colour.</summary>
    public IBrush? Accent { get => GetValue(AccentProperty); set => SetValue(AccentProperty, value); }
    /// <summary>It is written now: it glows.</summary>
    public bool Writes { get => GetValue(WritesProperty); set => SetValue(WritesProperty, value); }

    private double _angle = 20;
    private double _pulse;
    private TimeSpan? _last;
    private bool _asked;

    private static readonly IBrush Silver = new SolidColorBrush(Color.Parse("#D5DBE2"));
    private static readonly IBrush Plastic = new SolidColorBrush(Color.Parse("#66AEB8C4"));
    private static readonly IBrush Dye = new SolidColorBrush(Color.Parse("#381E3A4C"));

    public override void Render(DrawingContext context)
    {
        // Room for the glow
        var k = Math.Min(Bounds.Width, Bounds.Height) / (2 * Halo);
        if (k <= 0) return;
        using (context.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
        {
            if (Writes && Accent is ISolidColorBrush { Color: var colour })
                using (context.PushOpacity(Motion.Reduced ? 0.7 : 0.6 - 0.4 * Math.Cos(_pulse * 2 * Math.PI)))
                    context.DrawGeometry(Glow(colour), null, Ring(Edge - 1, Halo));
            context.DrawGeometry(Plastic, null, Ring(Hole, Clear));
            context.DrawGeometry(Silver, null, Ring(Clear, Edge));
            if (Written > 0) context.DrawGeometry(Dye, null, Ring(Inner, At));
            context.DrawGeometry(Rainbow(_angle), null, Ring(Inner, Outer));
        }
        if (Turns) Ask();
    }

    /// <summary>Where it is written now. The spiral takes the same length for each second, so the area grows evenly.</summary>
    private double At => Math.Sqrt(Inner * Inner + Math.Clamp(Written, 0, 1) * (Outer * Outer - Inner * Inner));

    /// <summary>Strongest right at the disc's edge, gone at the halo's. Light, also where the accent is dark (light mode).</summary>
    private static RadialGradientBrush Glow(Color accent)
    {
        var hsl = accent.ToHsl();
        var c = new HslColor(1, hsl.H, Math.Max(hsl.S, 0.85), Math.Max(hsl.L, 0.64)).ToRgb();
        GradientStop Stop(double at, byte alpha) => new(Color.FromArgb(alpha, c.R, c.G, c.B), at);
        return new RadialGradientBrush { GradientStops = [Stop(0, 255), Stop(Edge / Halo, 235), Stop(0.80, 110), Stop(0.90, 32), Stop(1, 0)] };
    }

    private static Geometry Ring(double inner, double outer) =>
        new CombinedGeometry(GeometryCombineMode.Exclude, new EllipseGeometry { RadiusX = outer, RadiusY = outer }, new EllipseGeometry { RadiusX = inner, RadiusY = inner });

    /// <summary>Two fans of colour across from each other: they turn with the disc.</summary>
    private static ConicGradientBrush Rainbow(double angle)
    {
        string[] colours = ["#00FF5A7A", "#A6FF7A8A", "#B3FFC46B", "#B3F6F58A", "#A67BE8A8", "#A66FC8FF", "#A6A98BFF", "#00D08BFF"];
        var stops = new GradientStops();
        foreach (var from in new[] { 0.0, 0.5 })
            for (var i = 0; i < colours.Length; i++) stops.Add(new GradientStop(Color.Parse(colours[i]), from + i * 0.045));
        return new ConicGradientBrush { Angle = angle, GradientStops = stops };
    }

    private void Ask()
    {
        if (_asked || TopLevel.GetTopLevel(this) is not { } top) return;
        _asked = true;
        top.RequestAnimationFrame(now =>
        {
            _asked = false;
            if (_last is { } last)
            {
                var seconds = (now - last).TotalSeconds;
                _angle = (_angle + seconds * 360 * TurnsPerSecond * Speed * Inner / At) % 360;
                _pulse = (_pulse + seconds / PulseSeconds) % 1;
            }
            _last = Turns ? now : null;
            InvalidateVisual();
        });
    }
}
