using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views;

/// <summary>One row of equally wide cards. Off-screen cards are hidden so Tab skips them, and slide smoothly when Offset changes.</summary>
public sealed class OneRow : Panel
{
    private static readonly TimeSpan SlideDuration = TimeSpan.FromMilliseconds(320);
    private static readonly TimeSpan HideDelay = TimeSpan.FromMilliseconds(360);
    private static readonly Easing SlideEasing = new SplineEasing(0.22, 1, 0.36, 1);

    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Columns), 1);
    public static readonly StyledProperty<int> OffsetProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Offset), 0);
    private static readonly StyledProperty<double> SlideOffsetProperty = AvaloniaProperty.Register<OneRow, double>("SlideOffset", 0);

    private readonly TranslateTransform _translate = new();
    private readonly Transitions _transitions =
    [
        new DoubleTransition { Property = SlideOffsetProperty, Duration = SlideDuration, Easing = SlideEasing },
    ];
    private CancellationTokenSource? _hideCts;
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
        Transitions = _transitions;
        Children.CollectionChanged += (_, _) => Snap();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        CancelHide();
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
            if (_hideCts is null) Hide();
            InvalidateMeasure();
            return;
        }
        if (change.Property == OffsetProperty)
            SlideTo(Math.Max(0, change.GetNewValue<int>()));
    }

    private void CancelHide()
    {
        if (_hideCts is null) return;
        _hideCts.Cancel();
        _hideCts.Dispose();
        _hideCts = null;
    }

    private void Snap()
    {
        CancelHide();
        var target = Math.Max(0, Offset);
        Transitions = null;
        SetValue(SlideOffsetProperty, (double)target);
        Transitions = _transitions;
        _translate.X = -target * _colWidth;
        Hide();
    }

    private void SlideTo(int target)
    {
        var from = GetValue(SlideOffsetProperty);
        if (Motion.Reduced || VisualRoot is null || _colWidth <= 0 || Math.Abs(from - target) < 0.001)
        {
            Snap();
            return;
        }

        CancelHide();
        var min = Math.Max(0, (int)Math.Floor(Math.Min(from, target)));
        var max = (int)Math.Ceiling(Math.Max(from, target)) + Columns;
        for (var i = 0; i < Children.Count; i++) Children[i].IsVisible = i >= min && i < max;
        InvalidateMeasure();

        SetValue(SlideOffsetProperty, (double)target);
        _ = HideAfterSlideAsync();
    }

    private async Task HideAfterSlideAsync()
    {
        var cts = _hideCts = new CancellationTokenSource();
        try
        {
            await Task.Delay(HideDelay, cts.Token);
            if (!cts.IsCancellationRequested) Hide();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (_hideCts == cts)
            {
                _hideCts = null;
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
