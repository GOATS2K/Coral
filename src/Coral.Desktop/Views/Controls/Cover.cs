using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Cover art, loaded asynchronously and drawn cropped to fill, with rounded corners and the boards' .5px inner edge.
/// With several <see cref="Sources"/> it draws the 2×2 mosaic used for playlists and the queue.
/// </summary>
public sealed class Cover : Control
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<Cover, Uri?>(nameof(Source));
    public static readonly StyledProperty<IReadOnlyList<Uri>?> SourcesProperty = AvaloniaProperty.Register<Cover, IReadOnlyList<Uri>?>(nameof(Sources));
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<Cover, double>(nameof(Radius), 8);
    public static readonly StyledProperty<IBrush?> EdgeProperty = AvaloniaProperty.Register<Cover, IBrush?>(nameof(Edge));
    public static readonly StyledProperty<IBrush?> PlaceholderProperty = AvaloniaProperty.Register<Cover, IBrush?>(nameof(Placeholder));
    /// <summary>Decode width in pixels; 0 picks twice the laid-out width (sharp on 2× displays).</summary>
    public static readonly StyledProperty<int> DecodeWidthProperty = AvaloniaProperty.Register<Cover, int>(nameof(DecodeWidth));

    /// <summary>
    /// Single covers only: when the source changes, keep the old cover until the new one has loaded, then fade it in
    /// over this long, ease-out (iOS R78: 240 ms on Now playing). Zero, or reduced motion, swaps at once.
    /// </summary>
    public static readonly StyledProperty<TimeSpan> CrossfadeProperty = AvaloniaProperty.Register<Cover, TimeSpan>(nameof(Crossfade));

    private readonly Bitmap?[] _images = new Bitmap?[4];
    private int _load;
    /// <summary>The cover fading out, and how far the new one has faded in (1 = done).</summary>
    private Bitmap? _from;
    private double _fade = 1;
    private DispatcherTimer? _fadeTimer;

    static Cover()
    {
        AffectsRender<Cover>(RadiusProperty, EdgeProperty, PlaceholderProperty);
    }

    public Uri? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public IReadOnlyList<Uri>? Sources { get => GetValue(SourcesProperty); set => SetValue(SourcesProperty, value); }
    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public IBrush? Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
    public IBrush? Placeholder { get => GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public int DecodeWidth { get => GetValue(DecodeWidthProperty); set => SetValue(DecodeWidthProperty, value); }
    public TimeSpan Crossfade { get => GetValue(CrossfadeProperty); set => SetValue(CrossfadeProperty, value); }

    private List<Uri> Urls => Sources is { Count: > 1 } many ? many.Take(4).ToList() : Source is { } one ? [one] : Sources is { Count: 1 } s ? [s[0]] : [];

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == SourcesProperty) Reload();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Reload();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // A first layout gives the decode size.
        if (e.PreviousSize.Width == 0 && DecodeWidth == 0) Reload();
    }

    private async void Reload()
    {
        var load = ++_load;
        var urls = Urls;
        // Crossfade: the old cover stays on screen while the new one loads.
        var fade = Crossfade > TimeSpan.Zero && urls.Count <= 1 && _images[0] is not null && IsEffectivelyVisible && !Motion.Reduced;
        StopFade();
        if (fade)
        {
            _from = _images[0];
            _fade = 0;
        }
        Array.Clear(_images);
        InvalidateVisual();
        if (urls.Count == 0 || Bounds.Width <= 0 && DecodeWidth == 0)
        {
            if (fade) StartFade(load);
            return;
        }
        var cell = urls.Count > 1 ? Bounds.Width / 2 : Bounds.Width;
        var width = DecodeWidth > 0 ? DecodeWidth : (int)Math.Ceiling(cell * 2);
        for (var i = 0; i < urls.Count; i++)
        {
            var bmp = await ImageStore.Shared.Get(urls[i], width);
            if (load != _load) return;
            _images[i] = bmp;
            InvalidateVisual();
        }
        if (fade) StartFade(load);
    }

    private void StartFade(int load)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var timer = new DispatcherTimer(TimeSpan.FromMilliseconds(16), DispatcherPriority.Render, (_, _) => { });
        timer.Tick += (_, _) =>
        {
            if (load != _load) return;
            var t = Math.Min(1, clock.Elapsed / Crossfade);
            _fade = Motion.EaseOut.Ease(t);
            InvalidateVisual();
            if (t >= 1) StopFade();
        };
        _fadeTimer = timer;
        timer.Start();
    }

    private void StopFade()
    {
        _fadeTimer?.Stop();
        _fadeTimer = null;
        _from = null;
        _fade = 1;
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var shape = new RoundedRect(bounds, Radius);
        using (context.PushClip(shape))
        {
            if (_from is { } old)
            {
                // Fading: the old cover underneath, the new cover (or the placeholder) over it at _fade.
                DrawFill(context, old, bounds);
                using (context.PushOpacity(_fade))
                {
                    if (Placeholder is { } ph) context.FillRectangle(ph, bounds);
                    if (_images[0] is { } now) DrawFill(context, now, bounds);
                }
            }
            else
            {
                DrawCovers(context, bounds);
            }
        }
        if (Edge is { } edge)
            context.DrawRectangle(null, new Pen(edge, 0.5), new RoundedRect(bounds.Deflate(0.25), Math.Max(0, Radius - 0.25)));
    }

    private void DrawCovers(DrawingContext context, Rect bounds)
    {
        if (Placeholder is { } p) context.FillRectangle(p, bounds);
        var urls = Urls;
        if (urls.Count > 1)
        {
            var w = bounds.Width / 2;
            var h = bounds.Height / 2;
            for (var i = 0; i < 4; i++)
                if (i < urls.Count && _images[i] is { } img)
                    DrawFill(context, img, new Rect(i % 2 * w, i / 2 * h, w, h));
        }
        else if (_images[0] is { } img)
        {
            DrawFill(context, img, bounds);
        }
    }

    /// <summary>object-fit: cover.</summary>
    private static void DrawFill(DrawingContext context, Bitmap img, Rect dest)
    {
        var src = img.Size;
        var scale = Math.Max(dest.Width / src.Width, dest.Height / src.Height);
        var w = dest.Width / scale;
        var h = dest.Height / scale;
        context.DrawImage(img, new Rect((src.Width - w) / 2, (src.Height - h) / 2, w, h), dest);
    }
}
