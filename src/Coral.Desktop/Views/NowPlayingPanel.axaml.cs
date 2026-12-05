using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Avalonia.Threading;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>W13 Up next panel: the next tracks and More like this (the player bar shows the playing track).</summary>
public partial class NowPlayingPanel : UserControl
{
    public NowPlayingPanel()
    {
        AvaloniaXamlLoader.Load(this);
        if (Chrome.Windows) this.FindControl<StackPanel>("Column")!.Margin = new Thickness(12, 40, 12, 24);
        var shell = () => TopLevel.GetTopLevel(this)?.DataContext as ShellViewModel;
        this.FindControl<Button>("CloseButton")!.Click += (_, _) => { if (shell() is { } s) s.NowPlayingOpen = false; };
        this.FindControl<Button>("SeeAllButton")!.Click += (_, _) => shell()?.GoQueueCommand.Execute(null);
        // W12 Find similar tracks: bring More like this to the top of the panel once it has laid out.
        Action scroll = () => Dispatcher.UIThread.Post(ScrollToSimilar, DispatcherPriority.Background);
        AttachedToVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested += scroll; };
        DetachedFromVisualTree += (_, _) => { if (shell() is { } s) s.SimilarRequested -= scroll; };

        _upNext = this.FindControl<ItemsControl>("UpNextRows")!;
        _similar = this.FindControl<ItemsControl>("SimilarRows")!;
        _area = this.FindControl<Panel>("UpNextArea")!;
        _line = this.FindControl<Border>("DropLine")!;
        _scroller = this.FindControl<ScrollViewer>("Scroller")!;
        _edgeScroll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _edgeScroll.Tick += (_, _) => EdgeScroll();
        AddHandler(PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, _) => EndDrag(), RoutingStrategies.Bubble, handledEventsToo: true);
    }

    // MARK: Drag (README ac51782): whole rows, the drop line, auto-scroll near the panel's edges.

    private const double Threshold = 4;
    private const double Edge = 40;
    private readonly ItemsControl _upNext, _similar;
    private readonly Panel _area;
    private readonly Border _line;
    private readonly ScrollViewer _scroller;
    private readonly DispatcherTimer _edgeScroll;
    private TrackRowViewModel? _pressed;
    private bool _fromSimilar;
    private Point _start;
    private bool _dragging;
    private int? _slot;
    private double _pointerY;

    private NowPlayingViewModel? Vm => DataContext as NowPlayingViewModel;

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || e.Source is not Visual v) return;
        if (v.FindAncestorOfType<Button>(includeSelf: true) is not { DataContext: TrackRowViewModel row } button || !button.Classes.Contains("tr")) return;
        var inUpNext = _upNext.IsVisualAncestorOf(button);
        if (!inUpNext && !_similar.IsVisualAncestorOf(button)) return;
        _pressed = row;
        _fromSimilar = !inUpNext;
        _start = e.GetPosition(this);
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (_pressed is null) return;
        var at = e.GetPosition(this);
        if (!_dragging)
        {
            if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { _pressed = null; return; }
            if (Math.Abs(at.Y - _start.Y) < Threshold && Math.Abs(at.X - _start.X) < Threshold) return;
            _dragging = true;
            e.Pointer.Capture(this); // the row's button lets go, so letting go here won't play it
            _edgeScroll.Start();
        }
        _pointerY = e.GetPosition(_scroller).Y;
        UpdateSlot(e.GetPosition(_upNext).Y);
        e.Handled = true;
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            _pressed = null;
            return;
        }
        var row = _pressed;
        var slot = _slot;
        var fromSimilar = _fromSimilar;
        e.Pointer.Capture(null);
        EndDrag();
        e.Handled = true;
        if (row is null || slot is not { } to || Vm is not { } vm) return;
        if (fromSimilar) vm.InsertIntoUpNext(row.Track, to);
        else vm.MoveUpNext(vm.UpNext.IndexOf(row), to);
    }

    private void EndDrag()
    {
        _dragging = false;
        _pressed = null;
        _slot = null;
        _line.IsVisible = false;
        _edgeScroll.Stop();
    }

    /// <summary>The gap the pointer is nearest within Up next (row midpoints), or none when it's outside the list.</summary>
    private void UpdateSlot(double y)
    {
        var count = Vm?.UpNext.Count ?? 0;
        var height = _upNext.Bounds.Height;
        // Dropping counts over Up next, with a row's slack above and below (an empty list still takes a drop).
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
            if (_upNext.ContainerFromIndex(i) is not Control c) continue;
            var top = c.TranslatePoint(default, _upNext)?.Y ?? 0;
            if (y < top + c.Bounds.Height / 2)
            {
                slot = i;
                lineY = top;
                break;
            }
        }
        _slot = slot;
        _line.Margin = new Thickness(12, Math.Max(0, lineY - 1), 12, 0);
        _line.IsVisible = true;
    }

    /// <summary>While dragging near the top or bottom of the panel, it scrolls (faster the nearer the edge).</summary>
    private void EdgeScroll()
    {
        if (!_dragging) return;
        var h = _scroller.Bounds.Height;
        var step = _pointerY < Edge ? -(Edge - _pointerY) / 4 : _pointerY > h - Edge ? (_pointerY - (h - Edge)) / 4 : 0;
        if (step == 0) return;
        _scroller.Offset = new Vector(0, Math.Clamp(_scroller.Offset.Y + step, 0, Math.Max(0, _scroller.Extent.Height - _scroller.Viewport.Height)));
    }

    private void ScrollToSimilar()
    {
        var scroller = this.FindControl<ScrollViewer>("Scroller")!;
        if (scroller.Content is not Visual content || this.FindControl<DockPanel>("MoreLikeThisHead")!.TranslatePoint(new Point(0, 0), content) is not { } at) return;
        scroller.Offset = new Vector(0, Math.Max(0, at.Y - 16));
    }
}
