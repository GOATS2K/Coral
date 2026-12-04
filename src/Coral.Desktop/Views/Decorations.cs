using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

/// <summary>
/// The page header's light source: the cover upside down, blurred 60px and saturated, blended as an overlay at .5
/// and fading out downwards (the boards' 480px band starting 96px into the page).
/// </summary>
public sealed class CoverGlow : Panel
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<CoverGlow, Uri?>(nameof(Source));

    private readonly Image _image = new()
    {
        Stretch = Stretch.UniformToFill,
        RenderTransform = new RotateTransform(180),
        Effect = new BlurEffect { Radius = 60 },
        Opacity = 0.5,
    };

    public CoverGlow()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        Height = 480;
        Margin = new Thickness(0, 96, 0, 0);
        ClipToBounds = false;
        RenderOptions.SetBitmapBlendingMode(_image, BitmapBlendingMode.Overlay);
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        OpacityMask = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
            EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Colors.Black, 0.3), new GradientStop(Colors.Transparent, 1) },
        };
        Children.Add(_image);
    }

    public Uri? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    protected override async void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != SourceProperty) return;
        var url = Source;
        _image.Source = null;
        if (url is null) return;
        // A small image scaled up and blurred looks the same as blurring the full one, at a fraction of the cost.
        var bmp = await ImageStore.Shared.Get(url, 96);
        if (Source == url) _image.Source = bmp;
    }
}

/// <summary>The playing row's three bars (55%, 100%, 70% of 14px), in the accent text colour.</summary>
public sealed class PlayingBars : Control
{
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<PlayingBars, IBrush?>(nameof(Foreground));

    static PlayingBars() => AffectsRender<PlayingBars>(ForegroundProperty);

    public PlayingBars()
    {
        Width = 14;
        Height = 14;
        VerticalAlignment = VerticalAlignment.Center;
        this[!ForegroundProperty] = new Avalonia.Markup.Xaml.MarkupExtensions.DynamicResourceExtension("Page.PlayingText");
    }

    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (Foreground is not { } brush) return;
        double[] heights = [0.55, 1, 0.7];
        for (var i = 0; i < 3; i++)
        {
            var h = 14 * heights[i];
            context.DrawRectangle(brush, null, new RoundedRect(new Rect(1 + i * 5, 14 - h, 3, h), 1));
        }
    }
}
