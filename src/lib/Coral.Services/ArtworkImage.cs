using System.Runtime.InteropServices;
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

    // The name SkiaSharp's own DllImports use
    private const string NativeLibraryName = "libSkiaSharp";

    private static readonly Lazy<string?> NativeLibraryProblem = new(ProbeNativeLibrary);

    /// <summary>
    /// Null when SkiaSharp's native library loads; otherwise one line for the log and the health check (on Linux most
    /// often a missing libfontconfig.so.1). Checked once. Nothing may touch an SK type before this says null: an SK
    /// object whose constructor fails still gets finalised, and its finalizer fails again on the finalizer thread,
    /// where nothing can catch it and the process dies (Overseer Linux QA).
    /// </summary>
    public static string? Unavailable => NativeLibraryProblem.Value;

    /// <summary>The raw loader message behind <see cref="Unavailable"/>, for a debug log.</summary>
    public static string? UnavailableDetail { get; private set; }

    // Loads the library the way SkiaSharp's DllImports would (same assembly, same search paths) without allocating any
    // SK object or running SkiaSharp's type initialisers
    private static string? ProbeNativeLibrary()
    {
        try
        {
            NativeLibrary.Load(NativeLibraryName, typeof(SKObject).Assembly, null);
            return null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or BadImageFormatException)
        {
            UnavailableDetail = ex.Message;
            return UnavailableReason(ex.Message);
        }
    }

    /// <summary>The friendly line for a loader message.</summary>
    public static string UnavailableReason(string loaderMessage) =>
        loaderMessage.Contains("fontconfig", StringComparison.OrdinalIgnoreCase)
            ? "Cover art is off. Install libfontconfig1 with your package manager."
            : "Cover art is off. The image library libSkiaSharp couldn’t load.";

    /// <summary>The image's width and height, read from its header without decoding it.</summary>
    public static (int Width, int Height) Dimensions(string path)
    {
        using var codec = OpenCodec(SKCodec.Create(path), path);
        var info = codec.Info;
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

    /// <summary>
    /// A progressive JPEG has the whole picture in its first passes, and the later ones sharpen it. One that is cut in a
    /// later pass gets the end mark it misses, so it can be read. Any other picture comes back as it is.
    /// </summary>
    public static byte[] WithEnd(byte[] picture)
    {
        ReadOnlySpan<byte> jpeg = [0xFF, 0xD8], progressive = [0xFF, 0xC2], pass = [0xFF, 0xDA], end = [0xFF, 0xD9];
        var start = picture.AsSpan().IndexOf(progressive);
        if (!picture.AsSpan().StartsWith(jpeg) || start < 0)
            return picture;
        var passes = picture.AsSpan(start);
        // From the fourth pass on, all three colour channels came through
        return passes.IndexOf(end) >= 0 || passes.Count(pass) < 4 ? picture : [.. picture, .. end];
    }

    /// <summary>An encoded picture (embedded artwork), written as a JPEG.</summary>
    public static void SaveAsJpeg(byte[] picture, string target)
    {
        using var data = SKData.CreateCopy(WithEnd(picture));
        using var bitmap = Decode(SKCodec.Create(data), "the embedded picture");
        SaveJpeg(bitmap, target);
    }

    /// <summary>
    /// Whether an encoded picture (embedded artwork) decodes completely. A cut one (its file ends early) or junk
    /// doesn't. Without the image library, every picture counts as whole: nothing can be checked.
    /// </summary>
    public static bool DecodesCompletely(byte[] picture)
    {
        if (Unavailable != null)
            return true;
        try
        {
            using var data = SKData.CreateCopy(WithEnd(picture));
            using var bitmap = Decode(SKCodec.Create(data), "the embedded picture");
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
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

    // LooksCut compares the two images at this size
    private const int CompareSize = 32;

    // The largest mean difference per channel of a row that matches: a JPEG saved again at quality 75 stays far below
    private const double RowMatches = 16;

    // The brightest a row may be, as the mean of its brightest channel, to count as black
    private const double RowIsBlack = 10;

    // The least a row must be, the same way, to show something (more than the noise of a dark area)
    private const double RowIsVisible = 24;

    /// <summary>
    /// Whether the saved cover is <paramref name="picture"/> with its lower part missing, as Coral saved a picture
    /// that ATL read only in part: the same size, its top rows match the picture, every row below them is black, and
    /// the picture shows something in those rows. A cover that is all black counts too. A cover from another picture
    /// doesn't, as its top doesn't match, and neither does a cover that is dark at the bottom, as all its rows match.
    /// </summary>
    public static bool LooksCut(string savedPath, byte[] picture)
    {
        using var data = SKData.CreateCopy(picture);
        using var whole = Decode(SKCodec.Create(data), "the embedded picture");
        using var saved = Load(savedPath);
        if (saved.Width != whole.Width || saved.Height != whole.Height)
            return false;

        var savedRows = Rows(saved, savedPath);
        var wholeRows = Rows(whole, "the embedded picture");
        var matching = 0;
        while (matching < CompareSize && Difference(savedRows[matching], wholeRows[matching]) <= RowMatches)
            matching++;
        // Scaling blurs where the picture stops: the two rows there may be part picture, part black. The rows below
        // them must all be black
        var first = matching + 2;
        var below = Enumerable.Range(first, Math.Max(0, CompareSize - first)).ToList();
        return below.Count > 0
               && below.All(row => Brightest(savedRows[row]) <= RowIsBlack)
               && below.Any(row => Brightest(wholeRows[row]) >= RowIsVisible);
    }

    /// <summary>
    /// Whether the saved cover shows <paramref name="picture"/>: the same size, and every row matches, as LooksCut
    /// compares them. A picture that can't be read never matches.
    /// </summary>
    public static bool SamePicture(string savedPath, byte[] picture)
    {
        try
        {
            using var data = SKData.CreateCopy(picture);
            using var whole = Decode(SKCodec.Create(data), "the embedded picture");
            using var saved = Load(savedPath);
            if (saved.Width != whole.Width || saved.Height != whole.Height)
                return false;
            var savedRows = Rows(saved, savedPath);
            var wholeRows = Rows(whole, "the embedded picture");
            return Enumerable.Range(0, CompareSize).All(row => Difference(savedRows[row], wholeRows[row]) <= RowMatches);
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    /// <summary>
    /// Whether the saved cover's last row is black. A cover cut by a short read always is (see <see cref="LooksCut"/>),
    /// so a cover that isn't needs no other check. Reads only the saved cover.
    /// </summary>
    public static bool BlackAtBottom(string savedPath)
    {
        using var saved = Load(savedPath);
        return Brightest(Rows(saved, savedPath)[^1]) <= RowIsBlack;
    }

    // The brightest a channel of any pixel may be in an all-black image (JPEG noise)
    private const int PixelIsBlack = 8;

    /// <summary>
    /// Whether every pixel of the image is black, so it shows nothing: some programs leave such an image in a music
    /// folder. Dark artwork has brighter pixels. False for an image that can't be read.
    /// </summary>
    public static bool AllBlack(string path)
    {
        try
        {
            using var image = Load(path);
            for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var c = image.GetPixel(x, y);
                if (c.Red > PixelIsBlack || c.Green > PixelIsBlack || c.Blue > PixelIsBlack)
                    return false;
            }
            return true;
        }
        catch (InvalidDataException)
        {
            return false;
        }
    }

    private static Rgb[][] Rows(SKBitmap bitmap, string what)
    {
        using var small = bitmap.Resize(new SKImageInfo(CompareSize, CompareSize), SKFilterQuality.Medium)
                          ?? throw new InvalidDataException($"Couldn't scale {what}");
        return Enumerable.Range(0, CompareSize)
            .Select(y => Enumerable.Range(0, CompareSize)
                .Select(x => small.GetPixel(x, y))
                .Select(c => new Rgb(c.Red, c.Green, c.Blue))
                .ToArray())
            .ToArray();
    }

    private static double Difference(Rgb[] a, Rgb[] b) =>
        a.Zip(b).Average(p => (Math.Abs(p.First.R - p.Second.R) + Math.Abs(p.First.G - p.Second.G) + Math.Abs(p.First.B - p.Second.B)) / 3.0);

    private static double Brightest(Rgb[] row) =>
        Math.Max(row.Average(p => p.R), Math.Max(row.Average(p => p.G), row.Average(p => p.B)));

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

    private static SKBitmap Load(string path) => Decode(SKCodec.Create(path), path);

    // SKBitmap.Decode throws ArgumentNullException when no codec recognises the bytes (Overseer QA: a FLAC with a junk
    // embedded picture failed the whole scan); the codec is opened and checked here instead.
    private static SKCodec OpenCodec(SKCodec? codec, string what) =>
        codec ?? throw new InvalidDataException($"Not an image Coral can read: {what}");

    // SKBitmap.Decode(codec), with one change: it also returns an image Skia could read only part of
    // (SKCodecResult.IncompleteInput), with black where the rest should be. That image is refused here.
    private static SKBitmap Decode(SKCodec? codec, string what)
    {
        using var opened = OpenCodec(codec, what);
        var info = opened.Info;
        if (info.AlphaType == SKAlphaType.Unpremul)
            info.AlphaType = SKAlphaType.Premul;
        // As SKBitmap.Decode does (2.88): no colour profile, so the original and its thumbnails look the same
        info.ColorSpace = null;
        var bitmap = new SKBitmap(info);
        var result = opened.GetPixels(info, bitmap.GetPixels());
        if (result == SKCodecResult.Success)
            return Flatten(bitmap);
        bitmap.Dispose();
        throw new InvalidDataException(result == SKCodecResult.IncompleteInput
            ? $"Part of {what} is missing"
            : $"Couldn't decode {what}");
    }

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
