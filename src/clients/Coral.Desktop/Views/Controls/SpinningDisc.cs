using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A CD in lavender and white, after the icon of Windows XP: the colours melt into each other, and the hub is clear. It turns
/// once a second. While it is written it glows in its own colours, blue, lilac and mint.
/// </summary>
public sealed class SpinningDisc : Control
{
    // In millimetres: the hole, the grey ring, the clear hub, the disc's edge, and how far the picture goes
    private const double Hole = 6.4, Grey = 10.3, Hub = 20.5, Edge = 60, Halo = 84;
    private const double BreathSeconds = 4.5, GlowTurnSeconds = 63;
    /// <summary>How long the disc takes to its full speed, and to rest.</summary>
    private const double EaseSeconds = 1.5;

    public static readonly StyledProperty<bool> TurnsProperty = AvaloniaProperty.Register<SpinningDisc, bool>(nameof(Turns));
    public static readonly StyledProperty<bool> WritesProperty = AvaloniaProperty.Register<SpinningDisc, bool>(nameof(Writes));

    static SpinningDisc() => AffectsRender<SpinningDisc>(TurnsProperty, WritesProperty);

    public SpinningDisc() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public bool Turns { get => GetValue(TurnsProperty); set => SetValue(TurnsProperty, value); }
    /// <summary>It is written now: it glows.</summary>
    public bool Writes { get => GetValue(WritesProperty); set => SetValue(WritesProperty, value); }

    private double _angle;
    private double _glowAngle;
    private double _breath;
    /// <summary>0 at rest, 1 at its full speed.</summary>
    private double _speed;
    private TimeSpan? _last;
    private bool _asked;

    /// <summary>Half of the disc, every 10 degrees. The other half is the same.</summary>
    private static readonly string[] Half =
    [
        "#EDEBFF", "#E7E5FF", "#DFDDFF", "#D8D6FF", "#D3D1FF", "#D3D1FF", "#D6D5FF", "#DBDAFF", "#DDDBFF",
        "#D9D7FF", "#D6D4FF", "#DFDDFF", "#F0EFFF", "#FBFBFF", "#FEFEFF", "#FCFCFF", "#F8F7FF", "#F2F1FF",
    ];
    private static readonly IBrush Colours = Conic([.. Half, .. Half, Half[0]]);
    private static readonly IBrush GreyRing = Solid("#666666");
    private static readonly IPen Sunk = Line("#40000000", 0.9);
    private static readonly Geometry Music = Ring(Hub - 0.1, Edge), Clear = Ring(Grey, Hub), Inner = Ring(Hole, Grey);

    /// <summary>What differs between dark and light mode. Light needs stronger colours, closer to the disc, and a shadow under it.</summary>
    private sealed record Look(IBrush Glow, IBrush GlowFades, double Reach, double Least, IBrush Plastic, IPen HubEdge, IBrush? Shadow)
    {
        public Geometry Around { get; } = Ring(Edge - 1, Reach);
    }

    private static readonly Look Dark = new(
        Conic("#8FB0F0", "#A9A8F2", "#D3B0F2", "#E9C3EE", "#BFD6F5", "#8FE3DC", "#82C6F0", "#8FB0F0"),
        Radial(("#F2000000", Out(0, Halo)), ("#8C000000", Out(0.25, Halo)), ("#42000000", Out(0.5, Halo)), ("#14000000", Out(0.75, Halo)), ("#00000000", 1)), Halo, 0.5,
        Radial(("#33DDE3FF", Grey / Hub), ("#1ADDE3FF", 0.7), ("#42DDE3FF", 1)), Line("#80FFFFFF", 0.5), null);
    private static readonly Look Light = new(
        Conic("#3F78F0", "#6A5CF0", "#A94FF0", "#E05FD6", "#6A9BF5", "#14C4B4", "#1FA4F0", "#3F78F0"),
        Radial(("#FF000000", Out(0, 74)), ("#A6000000", Out(0.3, 74)), ("#40000000", Out(0.6, 74)), ("#00000000", 1)), 74, 0.6,
        Radial(("#336E7796", Grey / Hub), ("#1A6E7796", 0.7), ("#426E7796", 1)), Line("#665A5F80", 0.5),
        Radial(("#40263054", 0.68), ("#23263054", 0.83), ("#00263054", 1)));
    /// <summary>The shadow lies a little lower than the disc, and never under its clear hub.</summary>
    private static readonly Geometry Under = new CombinedGeometry(GeometryCombineMode.Exclude, Circle(73, 5), Circle(Edge - 1));

    /// <summary>A place between the disc's edge (0) and the glow's end (1), as a part of the glow's radius.</summary>
    private static double Out(double part, double reach) => (Edge - 1 + part * (reach - Edge + 1)) / reach;

    private static IBrush Solid(string colour) => new SolidColorBrush(Color.Parse(colour)).ToImmutable();
    private static IPen Line(string colour, double width) => new Pen(new SolidColorBrush(Color.Parse(colour)), width).ToImmutable();

    private static IBrush Conic(params string[] colours)
    {
        var brush = new ConicGradientBrush();
        foreach (var (i, colour) in colours.Index()) brush.GradientStops.Add(new GradientStop(Color.Parse(colour), i / (colours.Length - 1.0)));
        return brush.ToImmutable();
    }

    private static IBrush Radial(params (string Colour, double At)[] stops)
    {
        var brush = new RadialGradientBrush();
        foreach (var (colour, at) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(colour), at));
        return brush.ToImmutable();
    }

    private static EllipseGeometry Circle(double radius, double down = 0) => new() { Center = new Point(0, down), RadiusX = radius, RadiusY = radius };
    private static Geometry Ring(double inner, double outer) => new CombinedGeometry(GeometryCombineMode.Exclude, Circle(outer), Circle(inner));
    private static Matrix Turned(double degrees) => Matrix.CreateRotation(Matrix.ToRadians(degrees));

    public override void Render(DrawingContext context)
    {
        var k = Math.Min(Bounds.Width, Bounds.Height) / (2 * Halo);
        if (k <= 0) return;
        var look = ActualThemeVariant == ThemeVariant.Light ? Light : Dark;
        using (context.PushTransform(Matrix.CreateScale(k, k) * Matrix.CreateTranslation(Bounds.Width / 2, Bounds.Height / 2)))
        {
            if (Writes)
            {
                var strength = look.Least + (1 - look.Least) * (Motion.Reduced ? 0.7 : 0.5 - 0.5 * Math.Cos(_breath * 2 * Math.PI));
                using (context.PushOpacity(strength))
                using (context.PushOpacityMask(look.GlowFades, new Rect(-look.Reach, -look.Reach, 2 * look.Reach, 2 * look.Reach)))
                using (context.PushTransform(Turned(_glowAngle)))
                    context.DrawGeometry(look.Glow, null, look.Around);
            }
            if (look.Shadow is { } shadow) context.DrawGeometry(shadow, null, Under);
            using (context.PushTransform(Turned(_angle))) context.DrawGeometry(Colours, null, Music);
            context.DrawGeometry(look.Plastic, null, Clear);
            context.DrawEllipse(null, look.HubEdge, default, Hub, Hub);
            context.DrawGeometry(GreyRing, null, Inner);
            context.DrawEllipse(null, Sunk, default, Hole + 0.4, Hole + 0.4);
        }
        if (Turns || _speed > 0) Ask();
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
                _speed = Math.Clamp(_speed + (Turns ? seconds : -seconds) / EaseSeconds, 0, 1);
                _angle = (_angle + _speed * seconds * 360) % 360;
                _glowAngle = (_glowAngle + seconds * 360 / GlowTurnSeconds) % 360;
                _breath = (_breath + seconds / BreathSeconds) % 1;
            }
            _last = Turns || _speed > 0 ? now : null;
            InvalidateVisual();
        });
    }
}
