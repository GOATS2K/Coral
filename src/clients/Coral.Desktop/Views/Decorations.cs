using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;
using Avalonia.VisualTree;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

/// <summary>
/// The page header's light source: the cover upside down, blurred 60px, at .5, fading out downwards (a
/// 480px band starting 96px into the page). The image overhangs the band by three σ, so the blur's see-through rim
/// stays outside (no box edges); the band also fades in at the top, so it has no hard line against the wash above.
/// <para>
/// Drawn with Skia directly rather than an Image with a BlurEffect and an OpacityMask: those go through 8-bit layers,
/// and the long, faint fade came out in visible steps on Windows. Here the blur and the mask happen in half floats,
/// and the band is rounded to 8 bits with noise first (<see cref="Controls.Dithering"/>). (The old Overlay blend mode
/// applied inside the mask's empty layer, where it equals a normal draw; this keeps that look.) The band is cached
/// until the size, scale, theme or cover changes.
/// </para>
/// </summary>
public sealed class CoverGlow : Control
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<CoverGlow, Uri?>(nameof(Source));

    /// <summary>CSS blur(60px) is a Gaussian with σ = 60px.</summary>
    private const float Sigma = 60;

    /// <summary>Three σ past the band on every side, so the blur's see-through rim never shows.</summary>
    private const float Overhang = 3 * Sigma;

    private const float GlowOpacity = 0.5f;

    /// <summary>The web's saturate(1.8).</summary>
    private const float Saturation = 1.8f;

    /// <summary>The CSS saturate(s) matrix (Filter Effects 1, feColorMatrix type="saturate").</summary>
    internal static float[] Saturate(float s) =>
    [
        0.213f + 0.787f * s, 0.715f - 0.715f * s, 0.072f - 0.072f * s, 0, 0,
        0.213f - 0.213f * s, 0.715f + 0.285f * s, 0.072f - 0.072f * s, 0, 0,
        0.213f - 0.213f * s, 0.715f - 0.715f * s, 0.072f + 0.928f * s, 0, 0,
        0, 0, 0, 1, 0,
    ];

    private SKImage? _cover;
    private SKImage? _band;
    private BandKey? _key;
    private BandKey? _wanted;

    public CoverGlow()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        Height = 480;
        Margin = new Thickness(0, 96, 0, 0);
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public Uri? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>
    /// Dark: fades in over the first quarter, holds, and fades out to 0 at the band's end. Light: 0 at
    /// the top, full 60% down the header, and 0 by the bottom of the header (the Play / Shuffle row,
    /// 240px into the page, 144px into the band), so the track list sits on the plain wash and its secondary text keeps
    /// 4.5:1 over any cover.
    /// </summary>
    internal static MaskStops Mask(bool light) => light
        ? new MaskStops([0, (float)HeaderFull, (float)HeaderEnd], [0, 255, 0])
        : new MaskStops([0, 0.25f, 0.3f, 1], [0, 255, 255, 0]);

    internal sealed record MaskStops(float[] Offsets, byte[] Alphas);

    /// <summary>The header's bottom within the band: (8 + 232 − 96) / 480.</summary>
    private const double HeaderEnd = (8 + 232 - 96) / 480.0;

    /// <summary>Light reaches full strength 60% down the header: (8 + .6 × 232 − 96) / 480.</summary>
    private const double HeaderFull = (8 + 0.6 * 232 - 96) / 480.0;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        var url = Source;
        _cover = null;
        _band = null; // the last cover's glow doesn't linger
        _key = _wanted = null;
        InvalidateVisual();
        if (url is not null) LoadCover(url).Forget();
    }

    private async Task LoadCover(Uri url)
    {
        // A small image scaled up and blurred looks the same as blurring the full one, at a fraction of the cost.
        var bmp = await ImageStore.Shared.Get(url, 96);
        if (Source != url || bmp is null) return;
        _cover = Pixels(bmp);
        InvalidateVisual();
    }

    /// <summary>A copy of the bitmap's pixels as a Skia image.</summary>
    private static SKImage? Pixels(Bitmap bmp)
    {
        var colorType = bmp.Format == PixelFormat.Rgba8888 ? SKColorType.Rgba8888 : bmp.Format == PixelFormat.Bgra8888 ? SKColorType.Bgra8888 : (SKColorType?)null;
        if (colorType is null) return null;
        var alpha = bmp.AlphaFormat switch { AlphaFormat.Unpremul => SKAlphaType.Unpremul, AlphaFormat.Opaque => SKAlphaType.Opaque, _ => SKAlphaType.Premul };
        var info = new SKImageInfo(bmp.PixelSize.Width, bmp.PixelSize.Height, colorType.Value, alpha);
        using var pixels = new SKBitmap(info);
        bmp.CopyPixels(new PixelRect(bmp.PixelSize), pixels.GetPixels(), info.BytesSize, info.RowBytes);
        return SKImage.FromBitmap(pixels);
    }

    public override void Render(DrawingContext context)
    {
        if (_cover is not { } cover) return;
        var scale = (float)Zoom.PixelsPerUnit(this);
        var size = new SKSizeI((int)Math.Ceiling(Bounds.Width * scale), (int)Math.Ceiling(Bounds.Height * scale));
        if (size.Width <= 0 || size.Height <= 0) return;
        var key = new BandKey(cover, size, scale, ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light);
        if (key != _key && key != _wanted) Build(key);
        // While a new band is on its way (a resize), the last one stretches to fit.
        if (_band is { } band) context.Custom(new Draw(new Rect(Bounds.Size), band, exact: key == _key));
    }

    private sealed record BandKey(SKImage Cover, SKSizeI Size, float Scale, bool Light);

    /// <summary>Makes the band on a worker thread (the blur takes tens of ms at 2×), then shows it if still wanted.</summary>
    private void Build(BandKey key) => BuildBand(key).Forget();

    private async Task BuildBand(BandKey key)
    {
        _wanted = key;
        var image = await Task.Run(() =>
        {
            using var band = Band(key);
            return Controls.Dithering.ToImage(band);
        });
        if (_wanted != key) return;
        _band = image;
        _key = key;
        InvalidateVisual();
    }

    /// <summary>
    /// The band at device pixels, in half floats: the cover turned over, blurred, at .5, then masked. The blur runs at
    /// a quarter of the size and is scaled up (it has nothing finer than σ = 60px in it, so nothing is lost).
    /// </summary>
    private static SKImage Band(BandKey key)
    {
        var cover = key.Cover;
        var size = key.Size;
        var scale = key.Scale;
        var w = size.Width / scale;
        var h = size.Height / scale;
        const float small = 0.25f;

        // Stretch.UniformToFill over the band plus its overhang, centred, then turned 180° about the centre.
        var dest = new SKRect(-Overhang, -Overhang, w + Overhang, h + Overhang);
        var fill = Math.Max(dest.Width / cover.Width, dest.Height / cover.Height);
        var srcW = dest.Width / fill;
        var srcH = dest.Height / fill;
        var src = SKRect.Create((cover.Width - srcW) / 2, (cover.Height - srcH) / 2, srcW, srcH);

        var blurredInfo = new SKImageInfo(Math.Max(1, (int)Math.Ceiling(size.Width * small)), Math.Max(1, (int)Math.Ceiling(size.Height * small)), SKColorType.RgbaF16, SKAlphaType.Premul);
        using var blurred = SKSurface.Create(blurredInfo);
        var b = blurred.Canvas;
        b.Clear(SKColors.Transparent);
        b.Scale(scale * small);
        b.RotateDegrees(180, dest.MidX, dest.MidY);
        // CSS filter: blur(60px) saturate(1.8), in that order (the web's .wash-art).
        using (var blur = SKImageFilter.CreateBlur(Sigma, Sigma))
        using (var saturate = SKColorFilter.CreateColorMatrix(Saturate(Saturation)))
        using (var filter = SKImageFilter.CreateColorFilter(saturate, blur))
        using (var paint = new SKPaint { ImageFilter = filter, FilterQuality = SKFilterQuality.High, Color = SKColors.White.WithAlpha((byte)Math.Round(255 * GlowOpacity)) })
            b.DrawImage(cover, src, dest, paint);
        using var blurredImage = blurred.Snapshot();

        using var surface = SKSurface.Create(new SKImageInfo(size.Width, size.Height, SKColorType.RgbaF16, SKAlphaType.Premul));
        var c = surface.Canvas;
        c.Clear(SKColors.Transparent);
        using (var up = new SKPaint { FilterQuality = SKFilterQuality.Medium })
            c.DrawImage(blurredImage, new SKRect(0, 0, blurredInfo.Width / small, blurredInfo.Height / small), up);
        c.Scale(scale);
        var stops = Mask(key.Light);
        using (var shader = SKShader.CreateLinearGradient(new SKPoint(0, 0), new SKPoint(0, h), stops.Alphas.Select(a => SKColors.Black.WithAlpha(a)).ToArray(), stops.Offsets, SKShaderTileMode.Clamp))
        using (var mask = new SKPaint { Shader = shader, BlendMode = SKBlendMode.DstIn })
            c.DrawRect(new SKRect(0, 0, w, h), mask);
        return surface.Snapshot();
    }

    private sealed class Draw(Rect bounds, SKImage image, bool exact) : ICustomDrawOperation
    {
        public Rect Bounds => bounds;
        public bool HitTest(Point p) => false;
        public bool Equals(ICustomDrawOperation? other) => false;
        public void Dispose() { }

        public void Render(ImmediateDrawingContext context)
        {
            if (context.TryGetFeature<ISkiaSharpApiLeaseFeature>() is not { } feature) return;
            using var lease = feature.Lease();
            using var paint = new SKPaint
            {
                // One image pixel per device pixel, so the dither reaches the screen as it is; smooth while stretched.
                FilterQuality = exact ? SKFilterQuality.None : SKFilterQuality.Low,
                Color = SKColors.White.WithAlpha((byte)Math.Round(255 * lease.CurrentOpacity)),
                // The web's mix-blend-mode: overlay, onto the Wash already drawn on this canvas. (Drawn
                // normally, the light band came out ~3× as saturated as the web's.)
                BlendMode = SKBlendMode.Overlay,
            };
            lease.SkCanvas.DrawImage(image, bounds.ToSKRect(), paint);
        }
    }
}

/// <summary>
/// The playing row's three bars in the accent text colour, as on the web and iOS: each scales 0.35→1 from the bottom,
/// 0.9s ease-in-out, alternating, offset by −0.3s, −0.6s and 0. They hold still while paused, with reduced motion, and
/// while hidden or detached (no timer runs then).
/// </summary>
public sealed class PlayingBars : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<PlayingBars, IBrush?>(nameof(Foreground));
    public static readonly StyledProperty<bool> PausedProperty = AvaloniaProperty.Register<PlayingBars, bool>(nameof(Paused));

    private const double Period = 0.9;
    private static readonly double[] Delays = [-0.3, -0.6, 0];
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private readonly Avalonia.Threading.DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(33) };

    static PlayingBars() => AffectsRender<PlayingBars>(ForegroundProperty);

    public PlayingBars()
    {
        Width = 14;
        Height = 14;
        VerticalAlignment = VerticalAlignment.Center;
        this[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Page.PlayingText");
        _timer.Tick += (_, _) => InvalidateVisual();
    }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public bool Paused { get => GetValue(PausedProperty); set => SetValue(PausedProperty, value); }

    /// <summary>For tests: whether the bars are moving.</summary>
    internal bool IsAnimating => _timer.IsEnabled;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Update();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == PausedProperty || change.Property == IsVisibleProperty) Update();
    }

    private void Update()
    {
        var run = this.IsAttachedToVisualTree() && IsVisible && !Paused && !Coral.Desktop.Theme.Motion.Reduced;
        if (run == _timer.IsEnabled) return;
        if (run)
        {
            _clock.Start();
            _timer.Start();
        }
        else
        {
            _clock.Stop(); // paused: they hold where they are
            _timer.Stop();
        }
        InvalidateVisual();
    }

    /// <summary>A bar's height (0.35–1) at <paramref name="seconds"/> into the animation.</summary>
    internal static double Scale(int bar, double seconds)
    {
        var t = (seconds - Delays[bar]) / Period % 2;
        var x = t < 1 ? t : 2 - t; // alternate
        return 0.35 + 0.65 * EaseInOut(x);
    }

    /// <summary>CSS ease-in-out, cubic-bezier(.42, 0, .58, 1): find the curve's t for x, return its y.</summary>
    internal static double EaseInOut(double x)
    {
        static double Bezier(double t, double p1, double p2) => 3 * (1 - t) * (1 - t) * t * p1 + 3 * (1 - t) * t * t * p2 + t * t * t;
        double lo = 0, hi = 1;
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            if (Bezier(mid, 0.42, 0.58) < x) lo = mid; else hi = mid;
        }
        return Bezier((lo + hi) / 2, 0, 1);
    }

    public override void Render(DrawingContext context)
    {
        if (Foreground is not { } brush) return;
        var now = _clock.Elapsed.TotalSeconds;
        for (var i = 0; i < 3; i++)
        {
            var h = 14 * Scale(i, now);
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(1 + i * 5, 14 - h, 3, h), 1));
        }
    }
}
