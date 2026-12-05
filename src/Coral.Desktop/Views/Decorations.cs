using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.VisualTree;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

/// <summary>
/// The page header's light source: the cover upside down, blurred 60px and saturated, blended as an overlay at .5
/// and fading out downwards (the boards' 480px band starting 96px into the page). The image overhangs the band by
/// twice the blur radius and the band clips it, so the blur's see-through rim stays outside (no box edges); the band
/// also fades in at the top, so it has no hard line against the wash above.
/// </summary>
public sealed class CoverGlow : Panel
{
    public static readonly StyledProperty<Uri?> SourceProperty = AvaloniaProperty.Register<CoverGlow, Uri?>(nameof(Source));

    private readonly Image _image = new()
    {
        Stretch = Stretch.UniformToFill,
        RenderTransform = new RotateTransform(180),
        Effect = new BlurEffect { Radius = BlurRadius },
        Opacity = 0.5,
        Margin = new Thickness(-Overhang),
    };

    /// <summary>
    /// CSS blur(60px) is a Gaussian with σ = 60px; Avalonia's Skia backend turns a radius into σ = 0.288675·r + 0.5
    /// (DrawingContextImpl.SkBlurRadiusToSigma), so the web's 60px blur is a radius of about 206 here.
    /// </summary>
    private const double Sigma = 60;
    private const double BlurRadius = (Sigma - 0.5) / 0.288675;

    /// <summary>Three σ past the band on every side, so the blur's see-through rim never shows.</summary>
    private const double Overhang = 3 * Sigma;

    public CoverGlow()
    {
        IsHitTestVisible = false;
        VerticalAlignment = VerticalAlignment.Top;
        Height = 480;
        Margin = new Thickness(0, 96, 0, 0);
        ClipToBounds = true;
        RenderOptions.SetBitmapBlendingMode(_image, BitmapBlendingMode.Overlay);
        RenderOptions.SetBitmapInterpolationMode(_image, BitmapInterpolationMode.HighQuality);
        OpacityMask = Mask(light: false);
        ActualThemeVariantChanged += (_, _) => OpacityMask = Mask(ActualThemeVariant == Avalonia.Styling.ThemeVariant.Light);
        Children.Add(_image);
        Children.Add(new Controls.Dither()); // the blurred glow bands too
    }

    public Uri? Source { get => GetValue(SourceProperty); set => SetValue(SourceProperty, value); }

    /// <summary>
    /// Dark: fades in over the first quarter, holds, and fades out to 0 at the band's end (no step where it stops; the
    /// mask is on the band, not the rotated image). Light (README e86bfb2, deb1e9a): 0 at the top, full 60% down the
    /// header, and 0 by the bottom of the header (the Play / Shuffle row, 240px into the page, 144px into the band), so the track
    /// list sits on the plain wash and its secondary text keeps 4.5:1 over any cover.
    /// </summary>
    private static LinearGradientBrush Mask(bool light) => new()
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
        GradientStops = light
            ? [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, HeaderFull), new GradientStop(Colors.Transparent, HeaderEnd)]
            : [new GradientStop(Colors.Transparent, 0), new GradientStop(Colors.Black, 0.25), new GradientStop(Colors.Black, 0.3), new GradientStop(Colors.Transparent, 1)],
    };

    /// <summary>The header's bottom within the band: (8 + 232 − 96) / 480.</summary>
    private const double HeaderEnd = (8 + 232 - 96) / 480.0;

    /// <summary>Light reaches full strength 60% down the header (README deb1e9a): (8 + .6 × 232 − 96) / 480.</summary>
    private const double HeaderFull = (8 + 0.6 * 232 - 96) / 480.0;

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
