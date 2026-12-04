using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Coral.Desktop.Services;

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

    private readonly Bitmap?[] _images = new Bitmap?[4];
    private int _load;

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
        Array.Clear(_images);
        InvalidateVisual();
        var urls = Urls;
        if (urls.Count == 0 || Bounds.Width <= 0 && DecodeWidth == 0) return;
        var cell = urls.Count > 1 ? Bounds.Width / 2 : Bounds.Width;
        var width = DecodeWidth > 0 ? DecodeWidth : (int)Math.Ceiling(cell * 2);
        for (var i = 0; i < urls.Count; i++)
        {
            var bmp = await ImageStore.Shared.Get(urls[i], width);
            if (load != _load) return;
            _images[i] = bmp;
            InvalidateVisual();
        }
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        if (bounds.Width <= 0 || bounds.Height <= 0) return;
        var shape = new RoundedRect(bounds, Radius);
        using (context.PushClip(shape))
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
        if (Edge is { } edge)
            context.DrawRectangle(null, new Pen(edge, 0.5), new RoundedRect(bounds.Deflate(0.25), Math.Max(0, Radius - 0.25)));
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
