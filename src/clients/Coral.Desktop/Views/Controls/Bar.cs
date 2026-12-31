using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// The 4px seek and volume bars: a rounded track with a filled part. Click or drag sets <see cref="Value"/>
/// (0...1); while dragging, <see cref="IsDragging"/> is set so the bound value can hold off live updates.
/// A position bar sets <see cref="Value"/> once, when the user lets go. A <see cref="FollowsDrag"/> bar (volume) sets it
/// on every move, and the mouse wheel moves it.
/// </summary>
public sealed class Bar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<Bar, double>(nameof(Value), defaultBindingMode: BindingMode.TwoWay);
    public static readonly StyledProperty<IBrush?> TrackProperty = AvaloniaProperty.Register<Bar, IBrush?>(nameof(Track));
    public static readonly StyledProperty<IBrush?> FillProperty = AvaloniaProperty.Register<Bar, IBrush?>(nameof(Fill));
    public static readonly StyledProperty<double> ThicknessProperty = AvaloniaProperty.Register<Bar, double>(nameof(Thickness), 4);
    public static readonly StyledProperty<bool> FollowsDragProperty = AvaloniaProperty.Register<Bar, bool>(nameof(FollowsDrag));
    public static readonly DirectProperty<Bar, bool> IsDraggingProperty =
        AvaloniaProperty.RegisterDirect<Bar, bool>(nameof(IsDragging), b => b.IsDragging, (b, v) => b.IsDragging = v, defaultBindingMode: BindingMode.OneWayToSource);

    public static readonly StyledProperty<IReadOnlyList<double>?> MarksProperty = AvaloniaProperty.Register<Bar, IReadOnlyList<double>?>(nameof(Marks));

    public static readonly StyledProperty<LoadedRange?> LoadedPartProperty = AvaloniaProperty.Register<Bar, LoadedRange?>(nameof(LoadedPart));
    /// <summary>Where the loaded part is drawn to: it moves to the end of <see cref="LoadedPart"/>.</summary>
    private static readonly StyledProperty<double> LoadedEndProperty = AvaloniaProperty.Register<Bar, double>("LoadedEnd");
    private readonly Transitions _growth = [new DoubleTransition { Property = LoadedEndProperty, Duration = TimeSpan.FromMilliseconds(500) }];

    /// <summary>The part that is loaded (0...1), under the filled part; null draws none.</summary>
    public LoadedRange? LoadedPart { get => GetValue(LoadedPartProperty); set => SetValue(LoadedPartProperty, value); }

    /// <summary>Small gaps in the bar (0...1): where a mix's tunes begin.</summary>
    public IReadOnlyList<double>? Marks { get => GetValue(MarksProperty); set => SetValue(MarksProperty, value); }

    /// <summary>What is at a place of the bar (0...1), shown above it under the mouse; null shows nothing.</summary>
    public Func<double, string?>? NameAt { get; set; }

    private bool _dragging;
    private double _dragValue;

    static Bar()
    {
        AffectsRender<Bar>(ValueProperty, LoadedPartProperty, LoadedEndProperty, MarksProperty, TrackProperty, FillProperty, ThicknessProperty);
        FocusableProperty.OverrideDefaultValue<Bar>(true);
    }

    public Bar()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public double Value { get => GetValue(ValueProperty); set => SetValue(ValueProperty, value); }
    public IBrush? Track { get => GetValue(TrackProperty); set => SetValue(TrackProperty, value); }
    public IBrush? Fill { get => GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public double Thickness { get => GetValue(ThicknessProperty); set => SetValue(ThicknessProperty, value); }
    public bool FollowsDrag { get => GetValue(FollowsDragProperty); set => SetValue(FollowsDragProperty, value); }
    public bool IsDragging { get => _dragging; set => SetAndRaise(IsDraggingProperty, ref _dragging, value); }

    /// <summary>Raised when the user lets go, with the chosen value.</summary>
    public event EventHandler<double>? Committed;

    public override void Render(DrawingContext context)
    {
        var w = Bounds.Width;
        var h = Bounds.Height;
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var t = Thickness;
        var y = (h - t) / 2;
        using var gaps = Marks is { Count: > 0 } marks ? context.PushGeometryClip(Between(marks, w, h)) : default(DrawingContext.PushedState?);
        if (Track is { } track) context.DrawRectangle(track, null, new RoundedRect(new Rect(0, y, w, t), t / 2));
        if (LoadedPart is { } loaded && Fill is { } quiet)
        {
            var x = Math.Min(w * loaded.Start, Math.Max(0, w - t));
            using var half = context.PushOpacity(0.5);
            context.DrawRectangle(quiet, null, new RoundedRect(new Rect(x, y, Math.Max(t, w * GetValue(LoadedEndProperty) - x), t), t / 2));
        }
        var v = Math.Clamp(IsDragging ? _dragValue : Value, 0, 1);
        if (Fill is { } fill && v > 0) context.DrawRectangle(fill, null, new RoundedRect(new Rect(0, y, Math.Max(t, w * v), t), t / 2));
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != LoadedPartProperty) return;
        var (before, now) = change.GetOldAndNewValue<LoadedRange?>();
        // Only growth moves. Another track, or a part that begins elsewhere, shows at once.
        // So do steps under a pixel, as a long mix makes: nobody sees them move, and animating them costs CPU all the time.
        var grows = before is { } b && now is { } n && (n.End - b.End) * Bounds.Width >= 1 && Math.Abs(n.Start - b.Start) < 0.01;
        Transitions = grows && !Motion.Reduced ? _growth : null;
        SetValue(LoadedEndProperty, now?.End ?? 0);
    }

    /// <summary>The bar without its gaps: 2px each.</summary>
    private static GeometryGroup Between(IReadOnlyList<double> marks, double width, double height)
    {
        var parts = new GeometryGroup();
        var from = 0.0;
        foreach (var x in marks.Select(m => m * width).Append(width + 1))
        {
            if (x - 1 > from) parts.Children.Add(new RectangleGeometry(new Rect(from, 0, x - 1 - from, height)));
            from = Math.Max(from, x + 1);
        }
        return parts;
    }

    private void ShowName(PointerEventArgs e)
    {
        var name = Bounds.Width > 0 ? NameAt?.Invoke(Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1)) : null;
        ToolTip.SetTip(this, name);
        ToolTip.SetShowDelay(this, 0);
        ToolTip.SetPlacement(this, PlacementMode.Pointer);
        ToolTip.SetVerticalOffset(this, -32);
        ToolTip.SetIsOpen(this, name is not null);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        if (NameAt is not null) ToolTip.SetIsOpen(this, false);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        e.Pointer.Capture(this);
        IsDragging = true;
        Follow(e);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (NameAt is not null) ShowName(e);
        if (IsDragging) Follow(e);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!IsDragging) return;
        Follow(e);
        IsDragging = false;
        e.Pointer.Capture(null);
        Value = _dragValue;
        Committed?.Invoke(this, _dragValue);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        var step = e.Key switch { Key.Left or Key.Down => -0.05, Key.Right or Key.Up => 0.05, _ => 0 };
        if (step == 0) return;
        Value = Math.Clamp(Value + step, 0, 1);
        e.Handled = true;
    }

    /// <summary>One wheel notch moves a <see cref="FollowsDrag"/> bar as far as an arrow key.</summary>
    private const double WheelStep = 0.05;

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!FollowsDrag || IsDragging || e.Delta.Y == 0) return;
        Value = Math.Clamp(Value + WheelStep * e.Delta.Y, 0, 1);
        e.Handled = true;
    }

    private void Follow(PointerEventArgs e)
    {
        _dragValue = Bounds.Width > 0 ? Math.Clamp(e.GetPosition(this).X / Bounds.Width, 0, 1) : 0;
        if (FollowsDrag) Value = _dragValue;
        InvalidateVisual();
    }
}
