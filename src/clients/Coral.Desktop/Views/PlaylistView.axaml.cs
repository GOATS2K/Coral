using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The playlist page. Its rows reorder by dragging the whole row with a mouse or pen (a drop line marks the gap, and
/// the page scrolls near its edges), or with Alt+↑ / Alt+↓ on a focused row. More like this rows never reorder.
/// </summary>
public partial class PlaylistView : UserControl
{
    private const double Threshold = 4;
    private const double Edge = 40;
    private readonly ItemsControl _rows;
    private readonly Border _line;
    private readonly DispatcherTimer _edgeScroll;
    private TrackRowViewModel? _pressed;
    private int _from;
    private Point _start;
    private bool _dragging;
    /// <summary>Offline: a drag started and was refused; the release is swallowed so it doesn't play.</summary>
    private bool _blocked;
    private int? _slot;
    /// <summary>The pointer in the scroller's space, so an edge scroll can find the gap under a pointer that stays still.</summary>
    private Point _pointer;

    public PlaylistView()
    {
        AvaloniaXamlLoader.Load(this);
        _rows = this.FindControl<ItemsControl>("Rows")!;
        _line = this.FindControl<Border>("DropLine")!;
        _edgeScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _edgeScroll.Tick += (_, _) => EdgeScroll();
        _rows.AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        _rows.AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        _rows.AddHandler(PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
        _rows.AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Direct, handledEventsToo: true);
        _rows.AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        DetachedFromVisualTree += (_, _) => EndDrag();
    }

    private PlaylistPageViewModel? Vm => DataContext as PlaylistPageViewModel;
    private ScrollViewer? Scroller => this.FindAncestorOfType<ScrollViewer>();

    // MARK: Keyboard

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down) || Vm is not { } vm) return;
        if (e.Source is not Visual v || v.FindAncestorOfType<Button>(includeSelf: true) is not { DataContext: TrackRowViewModel row } || !vm.Tracks.Contains(row)) return;
        e.Handled = true;
        var from = vm.Tracks.IndexOf(row);
        var to = from + (e.Key == Key.Up ? -1 : 1);
        if (to < 0 || to >= vm.Tracks.Count) return;
        vm.Move(from, to);
        // Focus stays on the moved row (its container is new once the list moved).
        Dispatcher.UIThread.Post(() => RowButton(vm.Tracks.IndexOf(row))?.Focus(NavigationMethod.Tab), DispatcherPriority.Loaded);
    }

    private Button? RowButton(int index) =>
        index >= 0 && _rows.ContainerFromIndex(index) is Control c
            ? c.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("tr"))
            : null;

    // MARK: Drag

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        // Mouse or pen only: on touch a press and hold opens the row menu.
        if (e.Pointer.Type == PointerType.Touch || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual v) return;
        if (v.FindAncestorOfType<Button>(includeSelf: true) is not { DataContext: TrackRowViewModel row } button || !button.Classes.Contains("tr")) return;
        var i = Vm?.Tracks.IndexOf(row) ?? -1;
        if (i < 0) return;
        _pressed = row;
        _from = i;
        _start = e.GetPosition(this);
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (_pressed is null) return;
        if (_blocked) { e.Handled = true; return; }
        var at = e.GetPosition(this);
        if (!_dragging)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _pressed = null; return; }
            if (Math.Abs(at.Y - _start.Y) < Threshold && Math.Abs(at.X - _start.X) < Threshold) return;
            if (Vm?.TryReorder() != true)
            {
                // Offline: nothing moves, and letting go must not play the row, so the list takes the pointer.
                _blocked = true;
                e.Pointer.Capture(_rows);
                e.Handled = true;
                return;
            }
            _dragging = true;
            _pressed.Dragging = true;
            e.Pointer.Capture(_rows); // the row's button lets go, so letting go here won't play it
            _edgeScroll.Start();
        }
        _pointer = Scroller is { } s ? e.GetPosition(s) : default;
        UpdateSlot(e.GetPosition(_rows).Y);
        e.Handled = true;
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (_blocked)
        {
            e.Pointer.Capture(null);
            EndDrag();
            e.Handled = true;
            return;
        }
        if (!_dragging)
        {
            _pressed = null;
            return;
        }
        var from = _from;
        var slot = _slot;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        // A gap below the row's own place is one less once the row has left it.
        if (slot is { } gap && Vm is { } vm) vm.Move(from, gap > from ? gap - 1 : gap);
    }

    private void EndDrag()
    {
        _dragging = false;
        _blocked = false;
        if (_pressed is { } dragged) dragged.Dragging = false;
        _pressed = null;
        _slot = null;
        _line.IsVisible = false;
        _edgeScroll.Stop();
    }

    /// <summary>Tracks from elsewhere are over the page (<see cref="FileDrag"/>): the line marks where they go. Away from the list that is its end.</summary>
    internal int ShowDrop(double y)
    {
        UpdateSlot(y);
        if (_slot is { } slot) return slot;
        var count = Vm?.Tracks.Count ?? 0;
        ShowLine(_rows.Bounds.Height);
        return count;
    }

    internal void HideDrop() => _line.IsVisible = false;

    private void ShowLine(double y)
    {
        _line.Margin = new Thickness(12, Math.Max(0, y - 1), 12, 0);
        _line.IsVisible = Vm is { Tracks.Count: > 0 };
    }

    /// <summary>The gap the pointer is nearest (row midpoints), or none when it's above or below the list.</summary>
    private void UpdateSlot(double y)
    {
        var count = Vm?.Tracks.Count ?? 0;
        var height = _rows.Bounds.Height;
        if (y < -26 || y > height + 26)
        {
            _slot = null;
            _line.IsVisible = false;
            return;
        }
        var slot = count;
        var lineY = height;
        for (var i = 0; i < count; i++)
        {
            if (_rows.ContainerFromIndex(i) is not Control c) continue;
            var top = c.TranslatePoint(default, _rows)?.Y ?? 0;
            if (y < top + c.Bounds.Height / 2)
            {
                slot = i;
                lineY = top;
                break;
            }
        }
        _slot = slot;
        ShowLine(lineY);
    }

    /// <summary>While dragging near the top or bottom of the page, it scrolls (faster the nearer the edge).</summary>
    private void EdgeScroll()
    {
        if (!_dragging || Scroller is not { } s) return;
        var h = s.Bounds.Height;
        var y = _pointer.Y;
        var step = y < Edge ? -(Edge - y) / 4 : y > h - Edge ? (y - (h - Edge)) / 4 : 0;
        if (step == 0) return;
        s.Offset = new Vector(0, Math.Clamp(s.Offset.Y + step, 0, Math.Max(0, s.Extent.Height - s.Viewport.Height)));
        s.UpdateLayout();
        if (s.TranslatePoint(_pointer, _rows) is { } at) UpdateSlot(at.Y);
    }
}
