using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Cover art, loaded asynchronously and drawn cropped to fill, with rounded corners and a .5px inner edge.
/// With several <see cref="Sources"/> it draws the 2×2 mosaic used for playlists and the queue.
/// <para>
/// Until a cover arrives it shows the frosted tile; a release with no artwork, or a cover that
/// fails to load, shows the tile with the outline note ("No cover"). In a mosaic each missing quarter is the tile with
/// square corners.
/// </para>
/// </summary>
public sealed class Cover : Control
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<Cover, Uri?>(nameof(Source));
    public static readonly StyledProperty<IReadOnlyList<Uri>?> SourcesProperty = AvaloniaProperty.Register<Cover, IReadOnlyList<Uri>?>(nameof(Sources));
    public static readonly StyledProperty<double> RadiusProperty = AvaloniaProperty.Register<Cover, double>(nameof(Radius), 8);
    public static readonly StyledProperty<IBrush?> EdgeProperty = AvaloniaProperty.Register<Cover, IBrush?>(nameof(Edge));
    /// <summary>
    /// Decode width in pixels at 100 % zoom; 0 picks the laid-out width times the display's scale and the zoom, at
    /// least twice the laid-out width (sharp on 2× displays).
    /// </summary>
    public static readonly StyledProperty<int> DecodeWidthProperty = AvaloniaProperty.Register<Cover, int>(nameof(DecodeWidth));

    /// <summary>
    /// Single covers only: when the source changes, keep the old cover until the new one has loaded, then fade it in
    /// over this long, ease-out (240 ms on Now playing). Zero, or reduced motion, swaps at once.
    /// </summary>
    public static readonly StyledProperty<TimeSpan> CrossfadeProperty = AvaloniaProperty.Register<Cover, TimeSpan>(nameof(Crossfade));

    /// <summary>
    /// Whether no source means "this release has no cover" (the note). The player bar turns it off while nothing is
    /// playing, when there's no release at all, so it shows the plain tile.
    /// </summary>
    public static readonly StyledProperty<bool> EmptyIsNoCoverProperty = AvaloniaProperty.Register<Cover, bool>(nameof(EmptyIsNoCover), true);

    /// <summary>Shows the whole picture, also when it is not square. Otherwise it is cropped to fill.</summary>
    public static readonly StyledProperty<bool> WholeProperty = AvaloniaProperty.Register<Cover, bool>(nameof(Whole));

    private readonly Bitmap?[] _images = new Bitmap?[4];
    /// <summary>Which covers failed to load (error, 404): those show the note.</summary>
    private readonly bool[] _failed = new bool[4];
    private int _load;
    /// <summary>The cover fading out, and how far the new one has faded in (1 = done).</summary>
    private Bitmap? _from;
    private double _fade = 1;
    private DispatcherTimer? _fadeTimer;

    static Cover()
    {
        AffectsRender<Cover>(RadiusProperty, EdgeProperty, WholeProperty);
    }

    public Cover() => ActualThemeVariantChanged += (_, _) => InvalidateVisual();

    public Uri? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }
    public IReadOnlyList<Uri>? Sources { get => GetValue(SourcesProperty); set => SetValue(SourcesProperty, value); }
    public double Radius { get => GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public IBrush? Edge { get => GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
    public int DecodeWidth { get => GetValue(DecodeWidthProperty); set => SetValue(DecodeWidthProperty, value); }
    public TimeSpan Crossfade { get => GetValue(CrossfadeProperty); set => SetValue(CrossfadeProperty, value); }
    public bool EmptyIsNoCover { get => GetValue(EmptyIsNoCoverProperty); set => SetValue(EmptyIsNoCoverProperty, value); }

    public bool Whole { get => GetValue(WholeProperty); set => SetValue(WholeProperty, value); }

    private List<Uri> Urls => Sources is { Count: > 1 } many ? many.Take(4).ToList() : Source is { } one ? [one] : Sources is { Count: 1 } s ? [s[0]] : [];

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SourceProperty || change.Property == SourcesProperty) Reload();
        else if (change.Property == EmptyIsNoCoverProperty)
        {
            UpdateName();
            InvalidateVisual();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Zoom.Shared.PropertyChanged += OnZoom;
        Reload();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        Zoom.Shared.PropertyChanged -= OnZoom;
        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>A larger zoom needs more pixels: load them, with the shown cover kept until they arrive.</summary>
    private void OnZoom(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(Zoom.Value) && (PixelWidth() != _width || !Urls.Select(Sized).SequenceEqual(Requested))) Reload(keepShown: true);
    }

    /// <summary>The width loaded last, in pixels.</summary>
    private int _width;

    /// <summary>The pixels one cover (a mosaic quarter) needs across at <paramref name="zoom"/> (default: the zoom in use).</summary>
    private int PixelWidth(double? zoom = null)
    {
        var z = zoom ?? Zoom.Shared.Value;
        if (DecodeWidth > 0) return (int)Math.Ceiling(DecodeWidth * Math.Max(1, z));
        var cell = Urls.Count > 1 ? Bounds.Width / 2 : Bounds.Width;
        return (int)Math.Ceiling(cell * Math.Max(2, (TopLevel.GetTopLevel(this)?.RenderScaling ?? 1) * z));
    }

    /// <summary>
    /// The picture for <paramref name="url"/>: zoomed in, a larger size when the screen pixels the cover covers are more
    /// than the page's size has. At 100 % and less, the page's size, as before zoom.
    /// </summary>
    private Uri Sized(Uri url)
    {
        if (Zoom.Shared.Value <= 1) return url;
        var cell = Urls.Count > 1 ? Bounds.Width / 2 : Bounds.Width;
        return CoverSizes.Sized(url, (int)Math.Ceiling(cell * Zoom.PixelsPerUnit(this)));
    }

    /// <summary>What the last load asked for (tests).</summary>
    internal IReadOnlyList<Uri> Requested { get; private set; } = [];

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // A first layout gives the decode size.
        if (e.PreviousSize.Width == 0 && DecodeWidth == 0) Reload();
    }

    private void Reload(bool keepShown = false) => LoadCovers(keepShown).Forget();

    private async Task LoadCovers(bool keepShown)
    {
        var load = ++_load;
        var urls = Urls;
        if (keepShown)
        {
            var wider = PixelWidth();
            _width = wider;
            var larger = Requested = urls.Select(Sized).ToList();
            for (var i = 0; i < urls.Count; i++)
            {
                var bigger = await ImageStore.Shared.Get(larger[i], wider);
                if (load != _load) return;
                if (bigger is null) continue;
                _images[i] = bigger;
                InvalidateVisual();
            }
            return;
        }
        // Crossfade: the old cover stays on screen while the new one loads.
        var fade = Crossfade > TimeSpan.Zero && urls.Count <= 1 && _images[0] is not null && IsEffectivelyVisible && !Motion.Reduced;
        StopFade();
        if (fade)
        {
            _from = _images[0];
            _fade = 0;
        }
        Array.Clear(_images);
        Array.Clear(_failed);
        UpdateName();
        InvalidateVisual();
        if (urls.Count == 0 || Bounds.Width <= 0 && DecodeWidth == 0)
        {
            if (fade) StartFade(load);
            return;
        }
        var width = _width = PixelWidth();
        var sized = Requested = urls.Select(Sized).ToList();
        for (var i = 0; i < urls.Count; i++)
        {
            var bmp = await ImageStore.Shared.Get(sized[i], width);
            if (load != _load) return;
            _images[i] = bmp;
            _failed[i] = bmp is null;
            UpdateName();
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
                    if (_images[0] is { } now) DrawFill(context, now, bounds);
                    else Tile(context, bounds, note: NoCover);
                }
            }
            else
            {
                DrawCovers(context, bounds);
            }
        }
        // The tile has its own edge; the .5px edge is for covers.
        if (Edge is { } edge && (_images[0] is not null || Urls.Count > 1))
            context.DrawRectangle(null, new Pen(edge, 0.5), new RoundedRect(bounds.Deflate(0.25), Math.Max(0, Radius - 0.25)));
    }

    private void DrawCovers(DrawingContext context, Rect bounds)
    {
        var urls = Urls;
        if (urls.Count > 1)
        {
            var w = bounds.Width / 2;
            var h = bounds.Height / 2;
            for (var i = 0; i < 4; i++)
            {
                var quarter = new Rect(i % 2 * w, i / 2 * h, w, h);
                if (i < urls.Count && _images[i] is { } img) DrawFill(context, img, quarter);
                else Tile(context, quarter, note: i >= urls.Count || _failed[i]);
            }
        }
        else if (_images[0] is { } img)
        {
            DrawFill(context, img, bounds);
        }
        else
        {
            Tile(context, bounds, note: NoCover);
        }
    }

    /// <summary>A single cover with no artwork, or one that failed to load.</summary>
    internal bool NoCover => Urls.Count == 0 ? EmptyIsNoCover : Urls.Count == 1 && _failed[0];

    /// <summary>"No cover" for screen readers; nothing while loading or once the cover is shown.</summary>
    private void UpdateName() => Avalonia.Automation.AutomationProperties.SetName(this, NoCover ? "No cover" : null);

    private bool Light => ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light;

    /// <summary>
    /// The frosted tile (rgba(30,36,44,.36) dark, rgba(255,255,255,.34) light) with a 1px inner edge and a 1px top
    /// highlight in white at .10 / .75, and, for "No cover", the outline note: min(30, 40% of the width), centred, only
    /// on tiles at least 28px wide, #B8C1CC dark / #4F5A67 light. The caller's clip gives the corners.
    /// </summary>
    private void Tile(DrawingContext context, Rect r, bool note)
    {
        var light = Light;
        context.FillRectangle(new SolidColorBrush(light ? Color.FromArgb(87, 255, 255, 255) : Color.FromArgb(92, 30, 36, 44)), r);
        var edge = new SolidColorBrush(light ? Color.FromArgb(191, 255, 255, 255) : Color.FromArgb(26, 255, 255, 255));
        var outer = r == new Rect(Bounds.Size) ? Radius : 0;
        context.DrawRectangle(null, new Pen(edge, 1), new RoundedRect(r.Deflate(0.5), Math.Max(0, outer - 0.5)));
        context.FillRectangle(edge, new Rect(r.X, r.Y + 1, r.Width, 1));
        if (!note || r.Width < 28) return;
        var size = Math.Min(30, 0.4 * r.Width);
        var scale = size / 24;
        var origin = new Point(r.X + (r.Width - size) / 2, r.Y + (r.Height - size) / 2);
        var ink = new SolidColorBrush(light ? Color.Parse("#4F5A67") : Color.Parse("#B8C1CC"));
        using (context.PushTransform(Matrix.CreateScale(scale, scale) * Matrix.CreateTranslation(origin.X, origin.Y)))
            context.DrawGeometry(null, new Pen(ink, 1.5, lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), Note);
    }

    /// <summary>The "No cover" note, in its 24-unit box: the stems and beam, and the two heads.</summary>
    private static readonly Geometry Note = Geometry.Parse("M9 18V6l10-2v12 M4 18a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0 M14 16a2.5 2.5 0 1 0 5 0a2.5 2.5 0 1 0 -5 0");

    /// <summary>object-fit: cover, or contain with <see cref="Whole"/>.</summary>
    private void DrawFill(DrawingContext context, Bitmap img, Rect dest)
    {
        var src = img.Size;
        if (Whole)
        {
            var fit = Math.Min(dest.Width / src.Width, dest.Height / src.Height);
            context.DrawImage(img, new Rect(src), dest.CenterRect(new Rect(src * fit)));
            return;
        }
        var scale = Math.Max(dest.Width / src.Width, dest.Height / src.Height);
        var w = dest.Width / scale;
        var h = dest.Height / scale;
        context.DrawImage(img, new Rect((src.Width - w) / 2, (src.Height - h) / 2, w, h), dest);
    }
}

/// <summary>Picks the artwork size a cover needs (no Avalonia, so it can be tested on its own).</summary>
public static class CoverSizes
{
    /// <summary>
    /// The server's artwork comes in 100 px (Small), 300 px (Medium) and the original. A cover covering more screen
    /// pixels than its size has asks for the next one (<c>size=</c> in both artwork URLs).
    /// </summary>
    public static Uri Sized(Uri url, int width)
    {
        var text = url.ToString();
        var at = text.IndexOf("size=", StringComparison.OrdinalIgnoreCase);
        if (at < 0) return url;
        var start = at + "size=".Length;
        var end = text.IndexOf('&', start);
        var size = end < 0 ? text[start..] : text[start..end];
        var bigger = size.ToLowerInvariant() switch
        {
            "small" when width > 300 => "Original",
            "small" when width > 100 => "Medium",
            "medium" when width > 300 => "Original",
            _ => null,
        };
        return bigger is null ? url : new Uri(text[..start] + bigger + (end < 0 ? "" : text[end..]), url.IsAbsoluteUri ? UriKind.Absolute : UriKind.Relative);
    }
}
