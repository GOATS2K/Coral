using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A Wash gradient, dithered. Avalonia's gradient brushes round straight to 8 bits, which on a long dark fade shows as
/// steps ~35px tall (seen on Windows). Here the fade is worked out in floats, given noise and then rounded
/// (<see cref="Dithering"/>), into a 128px-wide strip that repeats across. Takes the Lighting resource's vertical
/// <see cref="LinearGradientBrush"/> and follows its stops while they tween; any other brush is drawn as is.
/// </summary>
public sealed class Wash : Control
{
    public static readonly StyledProperty<IBrush?> BrushProperty = AvaloniaProperty.Register<Wash, IBrush?>(nameof(Brush));

    private const int Strip = 128;
    private GradientStops? _stops;
    private SKImage? _image;
    private string? _key;

    static Wash()
    {
        AffectsRender<Wash>(BrushProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<Wash>(false);
    }

    public IBrush? Brush { get => GetValue(BrushProperty); set => SetValue(BrushProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != BrushProperty) return;
        // Lighting tweens the colours by changing each stop in place: redraw when one changes.
        if (_stops is not null) foreach (var s in _stops) s.PropertyChanged -= StopChanged;
        _stops = (Brush as LinearGradientBrush)?.GradientStops;
        if (_stops is not null) foreach (var s in _stops) s.PropertyChanged += StopChanged;
    }

    private void StopChanged(object? sender, AvaloniaPropertyChangedEventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var scale = (float)(TopLevel.GetTopLevel(this)?.RenderScaling ?? 1);
        var height = (int)Math.Ceiling(bounds.Height * scale);
        if (Brush is not LinearGradientBrush b || b.GradientStops.Count < 2 || height <= 0)
        {
            if (Brush is { } other) context.FillRectangle(other, bounds);
            return;
        }
        var start = b.StartPoint.ToPixels(bounds);
        var end = b.EndPoint.ToPixels(bounds);
        if (start.X != end.X || start.Y == end.Y)
        {
            context.FillRectangle(b, bounds); // not a top-to-bottom fade: undithered
            return;
        }
        var stops = b.GradientStops.OrderBy(s => s.Offset).Select(s => new Stop(s.Offset, s.Color)).ToList();
        var key = $"{height}|{scale}|{start.Y}|{end.Y}|{string.Join(",", stops)}";
        if (key != _key)
        {
            _image = BuildStrip(stops, height, scale, start.Y, end.Y);
            _key = key;
        }
        context.Custom(new Draw(bounds, _image!, scale, b.Opacity));
    }

    private sealed record Stop(double Offset, Color Color);

    /// <summary>The fade down a strip <see cref="Strip"/> device pixels wide: unpremultiplied sRGB, as Skia does it.</summary>
    private static SKImage BuildStrip(List<Stop> stops, int height, float scale, double startY, double endY)
    {
        var rgba = new float[Strip * height * 4];
        for (var y = 0; y < height; y++)
        {
            var t = ((y + 0.5) / scale - startY) / (endY - startY);
            var c = ColourAt(stops, t);
            var a = c[3];
            for (var x = 0; x < Strip; x++)
            {
                var i = (y * Strip + x) * 4;
                rgba[i] = c[0] * a;
                rgba[i + 1] = c[1] * a;
                rgba[i + 2] = c[2] * a;
                rgba[i + 3] = a;
            }
        }
        return Dithering.ToImage(rgba, Strip, height);
    }

    private static float[] ColourAt(List<Stop> stops, double t)
    {
        var i = 1;
        while (i < stops.Count - 1 && t > stops[i].Offset) i++;
        var from = stops[i - 1];
        var to = stops[i];
        var span = to.Offset - from.Offset;
        var f = (float)(span <= 0 ? (t <= from.Offset ? 0 : 1) : Math.Clamp((t - from.Offset) / span, 0, 1));
        static float Mix(byte a, byte b, float f) => (a + (b - a) * f) / 255f;
        return [Mix(from.Color.R, to.Color.R, f), Mix(from.Color.G, to.Color.G, f), Mix(from.Color.B, to.Color.B, f), Mix(from.Color.A, to.Color.A, f)];
    }

    private sealed class Draw(Rect bounds, SKImage image, float scale, double opacity) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            // One image pixel per device pixel, nearest: the strip's values reach the screen as they are.
            using var shader = SKShader.CreateImage(image, SKShaderTileMode.Repeat, SKShaderTileMode.Clamp, SKMatrix.CreateScale(1 / scale, 1 / scale));
            using var paint = new SKPaint
            {
                Shader = shader,
                FilterQuality = SKFilterQuality.None,
                Color = SKColors.White.WithAlpha((byte)Math.Round(255 * opacity * lease.CurrentOpacity)),
            };
            lease.SkCanvas.DrawRect(bounds.ToSKRect(), paint);
        }
    }
}
