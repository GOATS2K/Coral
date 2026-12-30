using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views;

/// <summary>One row of equally wide cards. Off-screen cards are hidden so Tab skips them, and slide smoothly when Offset changes.</summary>
public sealed class OneRow : Panel
{
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(320);
    private static readonly Easing SlideEasing = new SplineEasing(0.22, 1, 0.36, 1);

    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Columns), 1);
    public static readonly StyledProperty<int> OffsetProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Offset), 0);
    private static readonly StyledProperty<double> SlideOffsetProperty = AvaloniaProperty.Register<OneRow, double>("SlideOffset", 0);

    private readonly TranslateTransform _translate = new();
    private CancellationTokenSource? _slideCts;
    private double _colWidth;

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public int Offset
    {
        get => GetValue(OffsetProperty);
        set => SetValue(OffsetProperty, value);
    }

    public OneRow()
    {
        RenderTransform = _translate;
        Children.CollectionChanged += (_, _) => Snap();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CancelSlide();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == SlideOffsetProperty)
        {
            _translate.X = -change.GetNewValue<double>() * _colWidth;
            return;
        }
        if (change.Property == ColumnsProperty)
        {
            if (_slideCts is null) Hide();
            InvalidateMeasure();
            return;
        }
        if (change.Property == OffsetProperty)
            _ = SlideToAsync(Math.Max(0, change.GetNewValue<int>()));
    }

    private void CancelSlide()
    {
        if (_slideCts is null) return;
        _slideCts.Cancel();
        _slideCts.Dispose();
        _slideCts = null;
    }

    private void Snap()
    {
        CancelSlide();
        var target = Math.Max(0, Offset);
        SetValue(SlideOffsetProperty, (double)target);
        _translate.X = -target * _colWidth;
        Hide();
    }

    private async Task SlideToAsync(int target)
    {
        var from = GetValue(SlideOffsetProperty);
        CancelSlide();
        if (Motion.Reduced || VisualRoot is null || _colWidth <= 0 || Math.Abs(from - target) < 0.001)
        {
            SetValue(SlideOffsetProperty, (double)target);
            _translate.X = -target * _colWidth;
            Hide();
            return;
        }

        var min = Math.Max(0, (int)Math.Floor(Math.Min(from, target)));
        var max = (int)Math.Ceiling(Math.Max(from, target)) + Columns;
        for (var i = 0; i < Children.Count; i++) Children[i].IsVisible = i >= min && i < max;
        InvalidateMeasure();

        var cts = _slideCts = new CancellationTokenSource();
        var anim = new Avalonia.Animation.Animation
        {
            Duration = SlideDuration,
            Easing = SlideEasing,
            Children =
            {
                new KeyFrame { Cue = new Cue(0), Setters = { new Setter(SlideOffsetProperty, from) } },
                new KeyFrame { Cue = new Cue(1), Setters = { new Setter(SlideOffsetProperty, (double)target) } },
            },
        };
        try
        {
            await anim.RunAsync(this, cts.Token);
            if (!cts.IsCancellationRequested)
            {
                SetValue(SlideOffsetProperty, (double)target);
                _translate.X = -target * _colWidth;
                Hide();
            }
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_slideCts == cts)
            {
                _slideCts = null;
                cts.Dispose();
            }
        }
    }

    private void Hide()
    {
        var start = Math.Max(0, Offset);
        for (var i = 0; i < Children.Count; i++) Children[i].IsVisible = i >= start && i < start + Columns;
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = availableSize.Width / Columns;
        foreach (var child in Children) child.Measure(new Size(width, double.PositiveInfinity));
        return new Size(availableSize.Width, Children.Select(c => c.DesiredSize.Height).DefaultIfEmpty().Max());
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        _colWidth = finalSize.Width / Columns;
        _translate.X = -GetValue(SlideOffsetProperty) * _colWidth;
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect(i * _colWidth, 0, _colWidth, finalSize.Height));
        return finalSize;
    }
}
