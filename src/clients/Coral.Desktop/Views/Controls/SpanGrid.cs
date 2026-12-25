using Avalonia;
using Avalonia.Controls;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// A grid of equal columns that its cells flow into, each as wide as its <see cref="IGridCell.Span"/> (0: the whole
/// width), as a CSS grid places them: a cell that does not fit the row starts the next one. With
/// <see cref="MinColumnWidth"/> it makes as many columns as fit, at least that wide.
/// </summary>
public sealed class SpanGrid : Panel
{
    public static readonly StyledProperty<int> ColumnsProperty = AvaloniaProperty.Register<SpanGrid, int>(nameof(Columns), 12);
    public static readonly StyledProperty<double> MinColumnWidthProperty = AvaloniaProperty.Register<SpanGrid, double>(nameof(MinColumnWidth));
    public static readonly StyledProperty<double> ColumnGapProperty = AvaloniaProperty.Register<SpanGrid, double>(nameof(ColumnGap), 12);
    public static readonly StyledProperty<double> RowGapProperty = AvaloniaProperty.Register<SpanGrid, double>(nameof(RowGap), 12);

    static SpanGrid() => AffectsMeasure<SpanGrid>(ColumnsProperty, MinColumnWidthProperty, ColumnGapProperty, RowGapProperty);

    public int Columns { get => GetValue(ColumnsProperty); set => SetValue(ColumnsProperty, value); }
    public double MinColumnWidth { get => GetValue(MinColumnWidthProperty); set => SetValue(MinColumnWidthProperty, value); }
    public double ColumnGap { get => GetValue(ColumnGapProperty); set => SetValue(ColumnGapProperty, value); }
    public double RowGap { get => GetValue(RowGapProperty); set => SetValue(RowGapProperty, value); }

    private int Count(double width) => MinColumnWidth > 0
        ? Math.Max(1, (int)((width + ColumnGap) / (MinColumnWidth + ColumnGap)))
        : Math.Max(1, Columns);

    private static int SpanOf(Control c, int columns) => c.DataContext is IGridCell { Span: > 0 and var span } ? Math.Min(span, columns) : columns;

    private sealed record Place(Control Child, int Column, int Span, int Row);

    private List<Place> Places(int columns)
    {
        var places = new List<Place>();
        int column = 0, row = 0;
        foreach (var child in Children)
        {
            if (!child.IsVisible) continue;
            var span = SpanOf(child, columns);
            if (column + span > columns)
            {
                column = 0;
                row++;
            }
            places.Add(new Place(child, column, span, row));
            column += span;
        }
        return places;
    }

    private double CellWidth(double width, int columns) => Math.Max(0, (width - ColumnGap * (columns - 1)) / columns);

    private double SpanWidth(double cell, int span) => cell * span + ColumnGap * (span - 1);

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsInfinity(availableSize.Width) ? 0 : availableSize.Width;
        var columns = Count(width);
        var cell = CellWidth(width, columns);
        var places = Places(columns);
        double height = 0;
        foreach (var row in places.GroupBy(p => p.Row))
        {
            double tallest = 0;
            foreach (var p in row)
            {
                p.Child.Measure(new Size(SpanWidth(cell, p.Span), double.PositiveInfinity));
                tallest = Math.Max(tallest, p.Child.DesiredSize.Height);
            }
            height += tallest + (row.Key > 0 ? RowGap : 0);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Count(finalSize.Width);
        var cell = CellWidth(finalSize.Width, columns);
        double y = 0;
        foreach (var row in Places(columns).GroupBy(p => p.Row))
        {
            if (row.Key > 0) y += RowGap;
            var tallest = row.Max(p => p.Child.DesiredSize.Height);
            foreach (var p in row)
                p.Child.Arrange(new Rect(p.Column * (cell + ColumnGap), y, SpanWidth(cell, p.Span), tallest));
            y += tallest;
        }
        return finalSize;
    }
}
