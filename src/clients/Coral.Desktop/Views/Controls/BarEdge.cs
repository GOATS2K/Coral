using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Automation.Provider;
using Avalonia.Controls;
using Avalonia.Input;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views.Controls;

/// <summary>What a drag or a key starts from: the width that shows, and the most there is room for.</summary>
public sealed record BarRoom(double Shown, double Most);

/// <summary>
/// The edge of the sidebar or Up next, which can be dragged. A double-click puts the bar back; the arrow keys move it.
/// While it is dragged it raises <see cref="Moved"/> at most once per frame, and <see cref="Chosen"/> once at the end.
/// Not a GridSplitter: that one writes the column itself between its minimum and maximum, so it can't jump to the
/// narrow sidebar.
/// </summary>
public sealed class BarEdge : Border
{
    private const double KeyStep = 16;

    private sealed record Drag(IPointer Pointer, double X, BarRoom From);

    private Drag? _drag;
    private double? _to;
    private bool _frameAsked;

    public BarEdge()
    {
        Focusable = true;
        Background = Avalonia.Media.Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.SizeWestEast);
        // On the bar's own edge: 1px at each side of it, as on the web.
        Child = new Border { Width = 2, Margin = new Thickness(3, 0, 0, 0), HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Left };
        DoubleTapped += (_, _) =>
        {
            Stop();
            Chosen?.Invoke(Limits!.Normal);
        };
    }

    public required BarLimits Limits { get; set; }

    /// <summary>The bar is on the window's right side, so it grows to the left.</summary>
    public bool OnRight { get; set; }

    /// <summary>Asked when a drag or a key starts; set by the window.</summary>
    public Func<BarRoom>? Room { get; set; }

    /// <summary>The width while dragging.</summary>
    public event Action<double>? Moved;

    /// <summary>The width to keep; null when a drag ends where it began. Not raised for a click.</summary>
    public event Action<double?>? Chosen;

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (Room is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Handled = true;
        // Touch: no press-and-hold menu, no scrolling.
        e.PreventGestureRecognition();
        e.Pointer.Capture(this);
        _drag = new Drag(e.Pointer, X(e), Room());
        PseudoClasses.Set(":dragging", true);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_drag is not { } drag || TopLevel.GetTopLevel(this) is not { } top) return;
        var by = X(e) - drag.X;
        var to = Limits.Fit(drag.From.Shown + (OnRight ? -by : by), drag.From.Most);
        // Still where it began: a chosen width the window has no room for stays.
        if (_to is null && to == drag.From.Shown) return;
        _to = to;
        if (_frameAsked) return;
        _frameAsked = true;
        top.RequestAnimationFrame(_ =>
        {
            _frameAsked = false;
            if (_drag is not null && _to is { } width) Moved?.Invoke(width);
        });
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        End();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        End();
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        // Up next closed, or the window got small, during the drag.
        if (change.Property == IsVisibleProperty && !IsVisible) End();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Left or Key.Right) || Room is null) return;
        e.Handled = true;
        MoveBy(e.Key == Key.Right == OnRight ? -KeyStep : KeyStep);
    }

    private void MoveBy(double by)
    {
        var from = Room!();
        var to = Limits.Step(from.Shown, by, from.Most);
        if (to != from.Shown) Chosen?.Invoke(to);
    }

    /// <summary>Measured from the grid the bars are in, which stays put while the edge moves, and is inside the zoom.</summary>
    private double X(PointerEventArgs e) => e.GetPosition(Parent as Visual).X;

    private void End()
    {
        if (_drag is not { } drag) return;
        var to = _to;
        Stop();
        if (to is not null) Chosen?.Invoke(to == drag.From.Shown ? null : to);
    }

    private void Stop()
    {
        var pointer = _drag?.Pointer;
        _drag = null;
        _to = null;
        PseudoClasses.Set(":dragging", false);
        pointer?.Capture(null);
    }

    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    /// <summary>Screen readers read and set the width, as on a slider.</summary>
    private sealed class Peer(BarEdge edge) : ControlAutomationPeer(edge), IRangeValueProvider
    {
        public bool IsReadOnly => false;
        public double Minimum => edge.Limits.Narrow ?? edge.Limits.Min;
        public double Maximum => edge.Limits.Max;
        public double Value => edge.Room?.Invoke().Shown ?? edge.Limits.Normal;
        public double SmallChange => KeyStep;
        public double LargeChange => KeyStep;
        public void SetValue(double value) => edge.Chosen?.Invoke(edge.Limits.Fit(value, edge.Room?.Invoke().Most ?? double.PositiveInfinity));
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Slider;
        protected override bool IsControlElementCore() => true;
        protected override bool IsContentElementCore() => true;
    }
}
