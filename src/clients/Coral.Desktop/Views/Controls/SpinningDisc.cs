using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// The CD from Coral's logo, colours and all. It turns as the drive turns it: faster at a higher speed, slower towards the
/// edge. While it is written a glow pulses under it. At the end it comes to rest as it lies in the logo.
/// </summary>
public sealed class SpinningDisc : Control
{
    // A CD in millimetres: the hole, the hub, the white ring, where the music begins and ends, the edge
    private const double Hole = 7.2, Hub = 18, White = 22, Inner = 23, Outer = 58, Edge = 60;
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

    private double _angle;
    private double _pulse;
    private TimeSpan? _last;
    private bool _asked;

    // Measured in the app icon; the squares hide the first and the last colour there
    private static readonly IBrush Colours = new LinearGradientBrush
    {
        StartPoint = RelativePoint.TopLeft, EndPoint = RelativePoint.BottomRight,
        GradientStops =
        [
            new(Color.Parse("#E6EEF7"), 0), new(Color.Parse("#B5D8F0"), 0.30), new(Color.Parse("#EBC9F2"), 0.48),
            new(Color.Parse("#FFE4B9"), 0.62), new(Color.Parse("#B9E7D8"), 0.80), new(Color.Parse("#CFE0F2"), 1),
        ],
    }.ToImmutable();
    private static readonly IBrush Frosted = new SolidColorBrush(Color.Parse("#CAD2DA")).ToImmutable();
    private static readonly IBrush Dark = new SolidColorBrush(Color.Parse("#0C0C14")).ToImmutable();
    private static readonly IPen WhiteLine = new Pen(new SolidColorBrush(Color.Parse("#99FFFFFF")), 1.2).ToImmutable();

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
            using (context.PushTransform(Matrix.CreateRotation(Matrix.ToRadians(_angle)))) context.DrawEllipse(Colours, null, default, Edge, Edge);
            context.DrawEllipse(null, WhiteLine, default, White, White);
            context.DrawEllipse(Frosted, null, default, Hub, Hub);
            context.DrawEllipse(Dark, null, default, Hole, Hole);
        }
        if (Turns || _angle > 0) Ask();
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
                if (Turns) _angle = (_angle + seconds * 360 * TurnsPerSecond * Speed * Inner / At) % 360;
                // The rest of the last turn, slower and slower
                else _angle = _angle + seconds * Math.Max(30, 2 * (360 - _angle)) is var next and < 360 ? next : 0;
                _pulse = (_pulse + seconds / PulseSeconds) % 1;
            }
            _last = Turns || _angle > 0 ? now : null;
            InvalidateVisual();
        });
    }
}
