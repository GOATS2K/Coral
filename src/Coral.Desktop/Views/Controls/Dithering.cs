using SkiaSharp;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Rounds float colours to 8 bits with noise added first, so a long faint fade comes out smooth instead of in steps
/// (seen on Windows in the wash and the cover glow). Done by hand rather than with SKPaint.IsDither: Skia only
/// dithers into some pixel formats (its native BGRA on the CPU, not RGBA), so the result would depend on the backend.
/// </summary>
internal static class Dithering
{
    private const int Tile = 128;

    /// <summary>Triangular noise in (−1, 1) LSB: the usual choice, it hides the steps without adding visible grain.</summary>
    private static readonly float[] Noise = MakeNoise();

    private static float[] MakeNoise()
    {
        var random = new Random(7);
        var noise = new float[Tile * Tile];
        for (var i = 0; i < noise.Length; i++) noise[i] = random.NextSingle() + random.NextSingle() - 1;
        return noise;
    }

    /// <summary>
    /// An 8-bit premultiplied image from premultiplied RGBA floats (0…1), four per pixel. Each pixel gets one noise
    /// value on all four channels, so colour never ends up above alpha.
    /// </summary>
    public static SKImage ToImage(float[] rgba, int width, int height)
    {
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var bytes = new byte[width * height * 4];
        for (var y = 0; y < height; y++)
        {
            var row = y % Tile * Tile;
            for (var x = 0; x < width; x++)
            {
                var n = Noise[row + x % Tile];
                var i = (y * width + x) * 4;
                for (var k = 0; k < 4; k++) bytes[i + k] = (byte)Math.Clamp(MathF.Round(rgba[i + k] * 255 + n), 0, 255);
            }
        }
        return SKImage.FromPixelCopy(info, bytes);
    }

    /// <summary>The same, from an image Skia drew in half floats (read back as floats first).</summary>
    public static SKImage? ToImage(SKImage image)
    {
        var info = new SKImageInfo(image.Width, image.Height, SKColorType.RgbaF32, SKAlphaType.Premul);
        var floats = new float[image.Width * image.Height * 4];
        unsafe
        {
            fixed (float* p = floats)
                if (!image.ReadPixels(info, (IntPtr)p, info.RowBytes, 0, 0)) return null;
        }
        return ToImage(floats, image.Width, image.Height);
    }
}
