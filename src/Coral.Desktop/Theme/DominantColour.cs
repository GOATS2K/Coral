using Avalonia.Media;

namespace Coral.Desktop.Theme;

/// <summary>The W15 play circle's colour and glyph.</summary>
public sealed record PlayColours(Color Fill, Color Glyph);

/// <summary>Hue 0…1, lightness and saturation, as Python's colorsys.</summary>
public readonly record struct HlsColour(double H, double L, double S);

/// <summary>
/// W15: a cover's dominant colour for the card's play circle (README "Round W15", reference dom.py). Pixels with
/// lightness under 8% or over 95% are skipped; the rest fall into 18 hue bins or grey (chroma &lt; .08). The hue bin
/// with the most area, counting half of each neighbour, wins, unless coloured pixels are under 12% (then grey). Its
/// hue is the circular mean; saturation is capped at 40% and lightness clamped to 32–72%. The glyph is #10141A or
/// white, whichever has more contrast on it.
/// </summary>
public static class DominantColour
{
    private const int Bins = 18;
    public static readonly Color DarkGlyph = Color.Parse("#10141A");

    public static PlayColours From(IReadOnlyList<Rgb> pixels)
    {
        var count = new int[Bins + 1]; // the last is grey
        var sin = new double[Bins + 1];
        var cos = new double[Bins + 1];
        var sat = new double[Bins + 1];
        var light = new double[Bins + 1];
        foreach (var p in pixels)
        {
            var hls = Hls(p);
            var h = hls.H;
            var l = hls.L;
            var s = hls.S;
            if (l < 0.08 || l > 0.95) continue;
            var bin = s * (1 - Math.Abs(2 * l - 1)) < 0.08 ? Bins : (int)(h * Bins) % Bins;
            count[bin]++;
            sin[bin] += Math.Sin(h * 2 * Math.PI);
            cos[bin] += Math.Cos(h * 2 * Math.PI);
            sat[bin] += s;
            light[bin] += l;
        }
        var counted = count.Sum();
        var coloured = counted - count[Bins];
        Color fill;
        if (counted == 0 || coloured < 0.12 * counted)
        {
            var l = count[Bins] > 0 ? light[Bins] / count[Bins] : 0.32;
            fill = CoverColors.Hsl(0, 0, Math.Clamp(l, 0.32, 0.72));
        }
        else
        {
            var best = 0;
            var bestScore = -1.0;
            for (var i = 0; i < Bins; i++)
            {
                var score = count[i] + 0.5 * (count[(i + Bins - 1) % Bins] + count[(i + 1) % Bins]);
                if (score > bestScore)
                {
                    bestScore = score;
                    best = i;
                }
            }
            var n = count[best];
            var hue = (Math.Atan2(sin[best], cos[best]) / (2 * Math.PI) + 1) % 1;
            fill = CoverColors.Hsl(hue * 360, Math.Min(sat[best] / n, 0.40), Math.Clamp(light[best] / n, 0.32, 0.72));
        }
        var glyph = CoverColors.Contrast(DarkGlyph, fill) >= CoverColors.Contrast(Colors.White, fill) ? DarkGlyph : Colors.White;
        return new PlayColours(fill, glyph);
    }

    /// <summary>Python's colorsys.rgb_to_hls: hue 0…1, lightness, saturation.</summary>
    internal static HlsColour Hls(Rgb p)
    {
        var max = Math.Max(p.R, Math.Max(p.G, p.B));
        var min = Math.Min(p.R, Math.Min(p.G, p.B));
        var l = (max + min) / 2;
        if (max == min) return new HlsColour(0, l, 0);
        var d = max - min;
        var s = l <= 0.5 ? d / (max + min) : d / (2 - max - min);
        var h = max == p.R ? (p.G - p.B) / d : max == p.G ? 2 + (p.B - p.R) / d : 4 + (p.R - p.G) / d;
        return new HlsColour((h / 6 + 1) % 1, l, s);
    }
}
