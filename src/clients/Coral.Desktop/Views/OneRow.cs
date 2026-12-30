using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views;

/// <summary>One row of equally wide cards. The ones that don't fit are hidden, so Tab skips them too.</summary>
public sealed class OneRow : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Columns), 1);
    public static readonly StyledProperty<int> OffsetProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Offset), 0);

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

    public OneRow() => Children.CollectionChanged += (_, _) => Hide();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ColumnsProperty && change.Property != OffsetProperty) return;
        Hide();
        InvalidateMeasure();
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
        var width = finalSize.Width / Columns;
        var start = Math.Max(0, Offset);
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect((i - start) * width, 0, width, finalSize.Height));
        return finalSize;
    }
}
