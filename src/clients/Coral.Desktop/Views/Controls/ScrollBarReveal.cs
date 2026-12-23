using Avalonia;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// When an overlay scroll bar is wide (#469): the <c>wide</c> class on the <see cref="ScrollBar"/>, which
/// <c>ScrollBar.axaml</c> draws. It widens <see cref="ShowDelay"/> after the pointer comes onto the bar, stays wide
/// while the thumb is held (also when the pointer leaves the bar), and goes back to the thin line <see cref="HideDelay"/>
/// after the pointer has left and the thumb is let go.
/// Fluent's own <see cref="ScrollBar.IsExpanded"/> missed the release: a press captures the pointer, Avalonia clears the
/// pointer-over state while the pointer is captured, and after a release away from the bar no exit came, so the bar
/// stayed wide.
/// All of it runs on the UI thread.
/// </summary>
public static class ScrollBarReveal
{
    public static readonly TimeSpan ShowDelay = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan HideDelay = TimeSpan.FromSeconds(2);

    public static readonly AttachedProperty<bool> IsEnabledProperty =
        AvaloniaProperty.RegisterAttached<ScrollBar, bool>("IsEnabled", typeof(ScrollBarReveal));

    private static readonly AttachedProperty<State?> StateProperty =
        AvaloniaProperty.RegisterAttached<ScrollBar, State?>("State", typeof(ScrollBarReveal));

    public static bool GetIsEnabled(ScrollBar bar) => bar.GetValue(IsEnabledProperty);
    public static void SetIsEnabled(ScrollBar bar, bool value) => bar.SetValue(IsEnabledProperty, value);

    static ScrollBarReveal()
    {
        IsEnabledProperty.Changed.AddClassHandler<ScrollBar>((bar, e) =>
        {
            bar.GetValue(StateProperty)?.Dispose();
            bar.SetValue(StateProperty, e.NewValue is true ? new State(bar) : null);
        });
    }

    private sealed class State : IDisposable
    {
        private readonly ScrollBar _bar;
        private readonly DispatcherTimer _timer;
        private bool _held;
        private bool _widen;

        public State(ScrollBar bar)
        {
            _bar = bar;
            _timer = new DispatcherTimer();
            _timer.Tick += OnTick;
            bar.PointerEntered += OnEntered;
            bar.PointerExited += OnExited;
            bar.AddHandler(Thumb.DragStartedEvent, OnDragStarted);
            bar.AddHandler(Thumb.DragCompletedEvent, OnDragCompleted);
        }

        private void OnEntered(object? sender, PointerEventArgs e) => After(ShowDelay, widen: true);

        private void OnExited(object? sender, PointerEventArgs e)
        {
            if (!_held) After(HideDelay, widen: false);
        }

        private void OnDragStarted(object? sender, VectorEventArgs e)
        {
            _held = true;
            _timer.Stop();
            Wide(true);
        }

        private void OnDragCompleted(object? sender, VectorEventArgs e)
        {
            _held = false;
            if (!_bar.IsPointerOver) After(HideDelay, widen: false);
        }

        private void After(TimeSpan delay, bool widen)
        {
            _timer.Stop();
            _widen = widen;
            _timer.Interval = delay;
            _timer.Start();
        }

        private void OnTick(object? sender, EventArgs e)
        {
            _timer.Stop();
            if (!_held) Wide(_widen);
        }

        private void Wide(bool wide) => _bar.Classes.Set("wide", wide);

        public void Dispose()
        {
            _timer.Stop();
            _timer.Tick -= OnTick;
            _bar.PointerEntered -= OnEntered;
            _bar.PointerExited -= OnExited;
            _bar.RemoveHandler(Thumb.DragStartedEvent, OnDragStarted);
            _bar.RemoveHandler(Thumb.DragCompletedEvent, OnDragCompleted);
            Wide(false);
        }
    }
}
