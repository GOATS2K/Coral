using Avalonia.Media;

namespace Coral.Desktop.Theme;

/// <summary>
/// Colours taken from the cover lighting the screen (docs/design/web/README.md "Tokens", ported from the iOS
/// CoverColors): the cover's main colour picks the hue; accent, cover-tinted secondary text and the Wash follow
/// from it, with lightness held so text on them keeps 4.5:1.
/// </summary>
public readonly record struct CoverColors(double Hue, double Saturation)
{
    /// <summary>Nothing playing, or no colourful area: coral (hue 5).</summary>
    public static readonly CoverColors None = new(5, 1);

    /// <summary>Accent fill: hsl(h 85% 66%) dark (ink #10141A on it), hsl(h 35% 36%) light (white on it).</summary>
    public Color AccentFill(bool light) => light
        ? LightAccent()
        : Hsl(Hue, 0.85, Math.Max(0.66, LightnessAtLeast(Hue, 0.85, 0.21)));

    /// <summary>Accent text over washes and glass: hsl(h 85% 85%) dark; the light accent in light mode.</summary>
    public Color AccentText(bool light) => light ? LightAccent() : Hsl(Hue, 0.85, 0.85);

    /// <summary>
    /// Light mode's accent, for fill and text (README Tokens, 54c646c): hsl(h 35% L), L from 36% down in 0.5% steps
    /// until it reaches 4.5:1 on the light Wash top hsl(h 32% 84%). Reds, blues and purples keep 36%.
    /// </summary>
    private Color LightAccent() => Hsl(Hue, 0.35, LightAccentLightness());

    private double LightAccentLightness()
    {
        var wash = Hsl(Hue, 0.32, 0.84);
        var l = 0.36;
        while (l > 0.05 && Contrast(Hsl(Hue, 0.35, l), wash) < 4.5) l -= 0.005;
        return l;
    }

    /// <summary>
    /// The playing track's title and bars. Dark: the accent text. Light (iOS R77, README 996c25a): hsl(h 35% L),
    /// L from 36% down in 0.25% steps until luminance is at most 0.11, so yellow, green and cyan clear 5:1;
    /// never lighter than the light accent, so it still reads on the Wash. Reds and blues keep 36%.
    /// </summary>
    public Color PlayingText(bool light)
    {
        if (!light) return AccentText(false);
        var l = 0.36;
        while (l > 0.05 && Luminance(Hsl(Hue, 0.35, l)) > 0.11) l -= 0.0025;
        return Hsl(Hue, 0.35, Math.Min(l, LightAccentLightness()));
    }

    /// <summary>
    /// Secondary text on cover-tinted surfaces (README "Refactoring UI rules", fe4f7c1): dark hsl(h 22% L), L the
    /// lowest that reaches 4.6:1 on the wash's top band (luminance .075); light hsl(h 25% L), L the highest that
    /// reaches 4.6:1 on the light wash top hsl(h 32% 84%).
    /// </summary>
    public Color SecondaryOnWash(bool light)
    {
        if (!light) return Hsl(Hue, 0.22, LightnessAtLeast(Hue, 0.22, SecondaryContrast * (DarkWashTop + 0.05) - 0.05));
        var top = Luminance(Hsl(Hue, 0.32, 0.84));
        return Hsl(Hue, 0.25, LightnessAtMost(Hue, 0.25, (top + 0.05) / SecondaryContrast - 0.05));
    }

    private const double SecondaryContrast = 4.6;
    private const double DarkWashTop = 0.075;

    /// <summary>
    /// The Wash behind page headers. Dark: hsl(h 40% L) at 0 / 45% / 70%, L capped so luminance stays ≤ .075 /
    /// .055 / .032, then the ground at 100%. Light: hsl(h 32% 84%) → hsl(h 22% 88%) → ground.
    /// </summary>
    public IReadOnlyList<GradientStop> Wash(bool light)
    {
        if (light)
            return
            [
                new GradientStop(Hsl(Hue, 0.32, 0.84), 0),
                new GradientStop(Hsl(Hue, 0.22, 0.88), 0.6),
                new GradientStop(Palette.Light.Ground, 1),
            ];
        double[] caps = [0.075, 0.055, 0.032];
        double[] offsets = [0, 0.45, 0.70];
        var stops = new List<GradientStop>();
        for (var i = 0; i < 3; i++)
            stops.Add(new GradientStop(Hsl(Hue, 0.40, LightnessAtMost(Hue, 0.40, caps[i])), offsets[i]));
        stops.Add(new GradientStop(Palette.Dark.Ground, 1));
        return stops;
    }

    // MARK: Colour maths

    /// <summary>CSS hsl(): hue in degrees, saturation and lightness 0...1.</summary>
    public static Color Hsl(double hue, double s, double l, byte alpha = 255)
    {
        hue = ((hue % 360) + 360) % 360;
        var c = (1 - Math.Abs(2 * l - 1)) * s;
        var hp = hue / 60;
        var x = c * (1 - Math.Abs(hp % 2 - 1));
        var rgb = hp switch
        {
            < 1 => new Rgb(c, x, 0),
            < 2 => new Rgb(x, c, 0),
            < 3 => new Rgb(0, c, x),
            < 4 => new Rgb(0, x, c),
            < 5 => new Rgb(x, 0, c),
            _ => new Rgb(c, 0, x),
        };
        var m = l - c / 2;
        return Color.FromArgb(alpha, To8(rgb.R + m), To8(rgb.G + m), To8(rgb.B + m));
    }

    private static byte To8(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);

    public static double Luminance(Color c)
    {
        static double F(byte v)
        {
            var x = v / 255d;
            return x <= 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * F(c.R) + 0.7152 * F(c.G) + 0.0722 * F(c.B);
    }

    public static double Contrast(Color a, Color b)
    {
        double la = Luminance(a), lb = Luminance(b);
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    private static double LuminanceOf(double h, double s, double l) => Luminance(Hsl(h, s, l));

    public static double LightnessAtMost(double h, double s, double cap)
    {
        double lo = 0, hi = 0.6;
        for (var i = 0; i < 30; i++)
        {
            var m = (lo + hi) / 2;
            if (LuminanceOf(h, s, m) <= cap) lo = m; else hi = m;
        }
        return lo;
    }

    public static double LightnessAtLeast(double h, double s, double floor)
    {
        double lo = 0.5, hi = 1;
        for (var i = 0; i < 30; i++)
        {
            var m = (lo + hi) / 2;
            if (LuminanceOf(h, s, m) >= floor) hi = m; else lo = m;
        }
        return hi;
    }

    /// <summary>
    /// The cover's hue, from 80×80 RGB pixels: median cut into 8 boxes, then the box with the best
    /// area^0.6 × colourfulness, ignoring near-black, near-white and grey boxes. With none, the biggest box's.
    /// </summary>
    public static CoverColors FromPixels(IReadOnlyList<Rgb> pixels)
    {
        if (pixels.Count == 0) return None;
        var boxes = new List<List<Rgb>> { pixels.ToList() };
        while (boxes.Count < 8)
        {
            boxes.Sort((a, b) => b.Count.CompareTo(a.Count));
            int? index = null, channel = null;
            for (var i = 0; i < boxes.Count; i++)
            {
                var b = boxes[i];
                double rr = b.Max(p => p.R) - b.Min(p => p.R), rg = b.Max(p => p.G) - b.Min(p => p.G), rb = b.Max(p => p.B) - b.Min(p => p.B);
                if (Math.Max(rr, Math.Max(rg, rb)) > 0)
                {
                    index = i;
                    channel = rr >= rg && rr >= rb ? 0 : rg >= rb ? 1 : 2;
                    break;
                }
            }
            if (index is not { } ix || channel is not { } ch) break;
            var box = boxes[ix];
            boxes.RemoveAt(ix);
            box.Sort((a, b) => Channel(a, ch).CompareTo(Channel(b, ch)));
            boxes.Add(box[..(box.Count / 2)]);
            boxes.Add(box[(box.Count / 2)..]);
        }
        double total = pixels.Count;
        Pick? best = null;
        var biggest = new Pick(0, 5, 1);
        foreach (var b in boxes.Where(b => b.Count > 0))
        {
            double r = b.Average(p => p.R), g = b.Average(p => p.G), bl = b.Average(p => p.B);
            double mx = Math.Max(r, Math.Max(g, bl)), mn = Math.Min(r, Math.Min(g, bl)), d = mx - mn, l = (mx + mn) / 2;
            var s = d == 0 ? 0 : d / (1 - Math.Abs(2 * l - 1));
            var h = 0d;
            if (d > 0)
            {
                h = mx == r ? (g - bl) / d % 6 : mx == g ? (bl - r) / d + 2 : (r - g) / d + 4;
                h = (h * 60 + 360) % 360;
            }
            var share = b.Count / total;
            if (share > biggest.Score) biggest = new Pick(share, h, s);
            if (d <= 0.04 || l <= 0.06 || l >= 0.94) continue;
            var score = Math.Pow(share, 0.6) * (0.08 + d);
            if (score > (best?.Score ?? -1)) best = new Pick(score, h, s);
        }
        var pick = best ?? biggest;
        return new CoverColors(Math.Round(pick.H), pick.S);
    }

    /// <summary>A box candidate: its score (or share, for the biggest), hue and saturation.</summary>
    private readonly record struct Pick(double Score, double H, double S);

    private static double Channel(Rgb p, int c) => c switch { 0 => p.R, 1 => p.G, _ => p.B };
}

/// <summary>A colour as 0...1 channels.</summary>
public readonly record struct Rgb(double R, double G, double B);
