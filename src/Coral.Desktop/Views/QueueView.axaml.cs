using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>The Queue page; rows are reordered by dragging their handles (52px rows).</summary>
public partial class QueueView : UserControl
{
    private const double RowHeight = 52;
    private int? _from;
    private double _startY;

    public QueueView()
    {
        AvaloniaXamlLoader.Load(this);
        var rows = this.FindControl<ItemsControl>("Rows")!;
        rows.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.Source is not Visual v || v.FindAncestorOfType<Border>(includeSelf: true) is not { } b || !b.Classes.Contains("handle")) return;
            if (b.DataContext is not TrackRowViewModel row) return;
            _from = row.Index;
            _startY = e.GetPosition(rows).Y;
            e.Pointer.Capture(rows);
            e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        rows.PointerReleased += (_, e) =>
        {
            if (_from is not { } from) return;
            _from = null;
            e.Pointer.Capture(null);
            var delta = (int)Math.Round((e.GetPosition(rows).Y - _startY) / RowHeight);
            if (delta != 0 && DataContext is QueuePageViewModel q) q.Move(from, from + delta);
        };
    }
}
