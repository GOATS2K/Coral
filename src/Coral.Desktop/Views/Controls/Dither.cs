using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Breaks up 8-bit banding in the wash and the cover glow (seen on Windows as steps across the fade): a static 128px
/// tile of faint white and black noise, at most ±<see cref="Strength"/>/255, drawn over the gradient and under the
/// content. Ignores the pointer.
/// </summary>
public sealed class Dither : Control
{
    private const int Tile = 128;
    private const int Strength = 3;
    private static WriteableBitmap? _noise;

    static Dither() => IsHitTestVisibleProperty.OverrideDefaultValue<Dither>(false);

    /// <summary>Premultiplied BGRA: each pixel is white or black at alpha 0…Strength (triangular, so most are near 0).</summary>
    private static unsafe WriteableBitmap Noise()
    {
        var bitmap = new WriteableBitmap(new PixelSize(Tile, Tile), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Premul);
        var random = new Random(7);
        using var buffer = bitmap.Lock();
        for (var y = 0; y < Tile; y++)
        {
            var row = (byte*)buffer.Address + y * buffer.RowBytes;
            for (var x = 0; x < Tile; x++)
            {
                var v = random.Next(Strength + 1) + random.Next(Strength + 1) - Strength; // -Strength…Strength
                var a = (byte)Math.Abs(v);
                var c = v > 0 ? a : (byte)0; // premultiplied white is (a, a, a, a); black is (0, 0, 0, a)
                row[x * 4] = c;
                row[x * 4 + 1] = c;
                row[x * 4 + 2] = c;
                row[x * 4 + 3] = a;
            }
        }
        return bitmap;
    }

    public override void Render(DrawingContext context)
    {
        _noise ??= Noise();
        var brush = new ImageBrush(_noise)
        {
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, Tile, Tile, RelativeUnit.Absolute),
            Stretch = Stretch.None,
        };
        context.FillRectangle(brush, new Rect(Bounds.Size));
    }
}
