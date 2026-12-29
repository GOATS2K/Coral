using Avalonia;
using Avalonia.Controls;

namespace Coral.Desktop.Views;

/// <summary>One row of equally wide cards. The ones that don't fit are hidden, so Tab skips them too.</summary>
public sealed class OneRow : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<OneRow, int>(nameof(Columns), 1);

    public int Columns
    {
        get => GetValue(ColumnsProperty);
        set => SetValue(ColumnsProperty, value);
    }

    public OneRow() => Children.CollectionChanged += (_, _) => Hide();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ColumnsProperty) return;
        Hide();
        InvalidateMeasure();
    }

    private void Hide()
    {
        for (var i = 0; i < Children.Count; i++) Children[i].IsVisible = i < Columns;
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
        for (var i = 0; i < Children.Count; i++) Children[i].Arrange(new Rect(i * width, 0, width, finalSize.Height));
        return finalSize;
    }
}
