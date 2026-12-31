using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// The shiny side of a CD-R. It turns as the drive turns it: faster at a higher speed, slower towards the edge. As on a real
/// one the light on it stays where it is, but for a small wobble: what goes round is the code at the hub. While it is
/// written a glow pulses under it. At the end it comes to rest with the code upright.
/// </summary>
public sealed class SpinningDisc : Control
{
    // A CD in millimetres: the hole, the clear hub, the dark mirror band, where the music begins and ends, the edge
    private const double Hole = 7.5, Hub = 20.5, Inner = 23, Outer = 58, Edge = 60;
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

    /// <summary>The light on the disc, clockwise from the top in degrees: sage and silver, and across from each other two
    /// white streaks with the colours of the rainbow close beside them.</summary>
    private static readonly IBrush Light = Conic(
        (0, "#C8B8A8"), (28, "#BDB6A3"), (40, "#7E9A94"), (50, "#6F918F"), (55, "#9BB5B2"), (59, "#F4FAFB"), (66, "#FFFFFF"), (70, "#E9C9F0"),
        (73, "#F5B7A8"), (76, "#F3E7A0"), (80, "#CBE8B4"), (88, "#B9CDB6"), (95, "#A9D8C0"), (99, "#5FC6C0"), (102, "#4E7FC0"), (106, "#48687A"),
        (112, "#6E9391"), (124, "#8DA79C"), (130, "#D7A890"), (137, "#D6CDA0"), (146, "#C3CDB8"), (190, "#C6CFBF"), (222, "#B6BFA6"), (230, "#C9A088"),
        (235, "#8FB5A0"), (240, "#BFE3EE"), (244, "#FFFFFF"), (250, "#FDF3FA"), (254, "#F0BDDF"), (257, "#F7D79A"), (260, "#D5EBA0"), (268, "#A6CFA6"),
        (274, "#B9D98A"), (279, "#E2C66C"), (283, "#DB857E"), (287, "#7C6AB8"), (291, "#3E6AA0"), (296, "#4F7F84"), (310, "#7C9C94"), (328, "#88A49A"),
        (336, "#BFAF9F"), (360, "#C8B8A8"));
    /// <summary>The music's area is a little darker at both of its ends.</summary>
    private static readonly IBrush Shade = Radial(("#59182228", Inner / Outer), ("#14182228", 0.52), ("#00182228", 0.70), ("#00182228", 0.90), ("#38182228", 1));
    private static readonly IBrush Gloss = new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0.2, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0.7, 1, RelativeUnit.Relative),
        GradientStops = [new(Color.Parse("#66FFFFFF"), 0), new(Color.Parse("#1FFFFFFF"), 0.38), new(Color.Parse("#00FFFFFF"), 0.5), new(Color.Parse("#1A101820"), 1)],
    }.ToImmutable();
    private static readonly IBrush Plastic = Radial(("#D9DDE3E8", Hole / Hub), ("#BFC3CCD4", 0.60), ("#CCD3DAE0", 0.88), ("#E6AEB9C2", 1));
    private static readonly IBrush Band = Solid("#E61C262C");
    private static readonly IBrush Etched = Solid("#CC26313A");
    private static readonly IPen Groove = Line("#12FFFFFF", 0.35), Rim = Line("#B3E6EEF2", 0.7), RimShade = Line("#4D1E2A32", 0.4), Moulded = Line("#80FFFFFF", 0.5);

    private static IBrush Solid(string colour) => new SolidColorBrush(Color.Parse(colour)).ToImmutable();
    private static IPen Line(string colour, double width) => new Pen(new SolidColorBrush(Color.Parse(colour)), width).ToImmutable();

    private static IBrush Conic(params (double Degrees, string Colour)[] stops)
    {
        var brush = new ConicGradientBrush();
        foreach (var (degrees, colour) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(colour), degrees / 360));
        return brush.ToImmutable();
    }

    private static IBrush Radial(params (string Colour, double At)[] stops)
    {
        var brush = new RadialGradientBrush();
        foreach (var (colour, at) in stops) brush.GradientStops.Add(new GradientStop(Color.Parse(colour), at));
        return brush.ToImmutable();
    }

    private static readonly Geometry Music = Ring(Inner, Outer), Clear = Ring(Hole, Hub), Mirror = Ring(Hub, Inner), Lip = Ring(Outer, Edge), Whole = Ring(Hub, Edge);
    /// <summary>The maker's code: its letters stand around the hub.</summary>
    private static readonly IReadOnlyList<FormattedText> Code = "CORAL  CD-R".Select(letter =>
        new FormattedText(letter.ToString(), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface(FontFamily.Default, weight: FontWeight.Bold), 5.5, Etched)).ToList();
    private const double LetterDegrees = 17;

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
            // No disc lies perfectly flat
            using (context.PushTransform(Turned(1.5 * Math.Sin(Matrix.ToRadians(_angle))))) context.DrawGeometry(Light, null, Music);
            context.DrawGeometry(Shade, null, Music);
            for (var r = Inner + 2.5; r < Outer; r += 2.5) context.DrawEllipse(null, Groove, default, r, r);
            context.DrawGeometry(Band, null, Mirror);
            context.DrawGeometry(Plastic, null, Clear);
            context.DrawGeometry(Plastic, null, Lip);
            context.DrawGeometry(Gloss, null, Whole);
            context.DrawEllipse(null, Moulded, default, Hub - 1, Hub - 1);
            context.DrawEllipse(null, Moulded, default, Hole + 0.4, Hole + 0.4);
            context.DrawEllipse(null, RimShade, default, Outer, Outer);
            context.DrawEllipse(null, Rim, default, Edge - 0.4, Edge - 0.4);
            foreach (var (i, letter) in Code.Index())
                using (context.PushTransform(Turned(_angle + (i - (Code.Count - 1) / 2.0) * LetterDegrees)))
                    context.DrawText(letter, new Point(-letter.Width / 2, -14 - letter.Height / 2));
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

    private static Matrix Turned(double degrees) => Matrix.CreateRotation(Matrix.ToRadians(degrees));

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
