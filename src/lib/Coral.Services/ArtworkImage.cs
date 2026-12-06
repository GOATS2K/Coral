using SkiaSharp;

namespace Coral.Services;

/// <summary>
/// The image work behind album artwork, on SkiaSharp (the engine the desktop app ships through Avalonia): sizes, JPEG
/// thumbnails and the prominent colours.
/// </summary>
public static class ArtworkImage
{
    // The JPEG quality artwork was written with before (ImageSharp's default)
    private const int JpegQuality = 75;

    /// <summary>The image's width and height, read from its header without decoding it.</summary>
    public static (int Width, int Height) Dimensions(string path)
    {
        var info = SKBitmap.DecodeBounds(path);
        if (info.Width <= 0 || info.Height <= 0)
            throw new InvalidDataException($"Not an image Coral can read: {path}");
        return (info.Width, info.Height);
    }

    /// <summary>The image scaled to exactly <paramref name="width"/>×<paramref name="height"/> (a cubic filter), as a JPEG.</summary>
    public static void SaveResizedJpeg(string source, string target, int width, int height)
    {
        using var bitmap = Load(source);
        using var resized = bitmap.Resize(new SKImageInfo(width, height), SKFilterQuality.High)
                            ?? throw new InvalidDataException($"Couldn't resize {source}");
        SaveJpeg(resized, target);
    }

    /// <summary>An encoded picture (embedded artwork), written as a JPEG.</summary>
    public static void SaveAsJpeg(byte[] picture, string target)
    {
        using var bitmap = Flatten(SKBitmap.Decode(picture) ?? throw new InvalidDataException("Not an image Coral can read"));
        SaveJpeg(bitmap, target);
    }

    /// <summary>
    /// The image's three brightest prominent colours as "#RRGGBB": the image is scaled to 150 pixels wide, reduced to a
    /// six-colour palette, and the palette sorted by perceived brightness.
    /// </summary>
    public static string[] ProminentColors(string path)
    {
        using var bitmap = Load(path);
        var height = Math.Max(1, (int)Math.Round(bitmap.Height * 150.0 / bitmap.Width));
        using var small = bitmap.Resize(new SKImageInfo(150, height), SKFilterQuality.None)
                          ?? throw new InvalidDataException($"Couldn't scale {path}");

        var pixels = new List<Rgb>(small.Width * small.Height);
        for (var x = 0; x < small.Width; x++)
        for (var y = 0; y < small.Height; y++)
        {
            var c = small.GetPixel(x, y);
            pixels.Add(new Rgb(c.Red, c.Green, c.Blue));
        }

        return Palette(pixels, 6)
            .Distinct()
            .OrderByDescending(Brightness)
            .Take(3)
            .Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}")
            .ToArray();
    }

    public readonly record struct Rgb(byte R, byte G, byte B);

    /// <summary>
    /// A palette of up to <paramref name="colours"/>: the box with the widest channel range is split at the middle of
    /// that range, until there are enough boxes, and each box gives its average colour. Splitting by value rather than
    /// by pixel count keeps small, vivid accents apart from large backgrounds.
    /// </summary>
    public static List<Rgb> Palette(List<Rgb> pixels, int colours)
    {
        if (pixels.Count == 0)
            return [];
        var boxes = new List<List<Rgb>> { pixels };
        while (boxes.Count < colours)
        {
            var (box, channel, range) = boxes
                .Select(b =>
                {
                    var (ch, r) = Widest(b);
                    return (Box: b, Channel: ch, Range: r);
                })
                .OrderByDescending(b => b.Range)
                .First();
            if (range == 0)
                break; // every box is one colour
            var sorted = box.OrderBy(p => Channel(p, channel)).ToList();
            var middle = (Channel(sorted[0], channel) + Channel(sorted[^1], channel)) / 2;
            var cut = sorted.FindIndex(p => Channel(p, channel) > middle);
            boxes.Remove(box);
            boxes.Add(sorted[..cut]);
            boxes.Add(sorted[cut..]);
        }
        return boxes.Select(Average).ToList();
    }

    private static (int Channel, int Range) Widest(List<Rgb> box)
    {
        if (box.Count < 2)
            return (0, 0);
        var ranges = new[]
        {
            box.Max(p => p.R) - box.Min(p => p.R),
            box.Max(p => p.G) - box.Min(p => p.G),
            box.Max(p => p.B) - box.Min(p => p.B),
        };
        var channel = Array.IndexOf(ranges, ranges.Max());
        return (channel, ranges[channel]);
    }

    private static int Channel(Rgb p, int channel) => channel switch { 0 => p.R, 1 => p.G, _ => p.B };

    private static Rgb Average(List<Rgb> box) => new(
        (byte)Math.Round(box.Average(p => p.R)),
        (byte)Math.Round(box.Average(p => p.G)),
        (byte)Math.Round(box.Average(p => p.B)));

    // https://www.nbdtech.com/Blog/archive/2008/04/27/Calculating-the-Perceived-Brightness-of-a-Color.aspx
    private static int Brightness(Rgb c) => (int)Math.Sqrt(c.R * c.R * .241 + c.G * c.G * .691 + c.B * c.B * .068);

    private static SKBitmap Load(string path) =>
        Flatten(SKBitmap.Decode(path) ?? throw new InvalidDataException($"Not an image Coral can read: {path}"));

    /// <summary>
    /// An opaque copy of an image with transparency, laid on white (JPEG has no alpha, and Skia's encoder would
    /// otherwise lay it on black); an opaque image is returned as it is.
    /// </summary>
    private static SKBitmap Flatten(SKBitmap bitmap)
    {
        if (bitmap.AlphaType == SKAlphaType.Opaque)
            return bitmap;
        var flat = new SKBitmap(new SKImageInfo(bitmap.Width, bitmap.Height, SKColorType.Rgba8888, SKAlphaType.Opaque));
        using (var canvas = new SKCanvas(flat))
        {
            canvas.Clear(SKColors.White);
            canvas.DrawBitmap(bitmap, 0, 0);
        }
        bitmap.Dispose();
        return flat;
    }

    private static void SaveJpeg(SKBitmap bitmap, string target)
    {
        using var data = bitmap.Encode(SKEncodedImageFormat.Jpeg, JpegQuality)
                         ?? throw new InvalidDataException($"Couldn't encode {target}");
        using var file = File.Create(target);
        data.SaveTo(file);
    }
}
