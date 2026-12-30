using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// <c>c:OnScreen.Watch</c> gives a control the class <c>onScreen</c> while it and everything around it is visible.
/// Avalonia runs a style's animation on a hidden control too, and draws the window again for each of its frames, so an
/// endless animation belongs in a style with this class.
/// </summary>
public static class OnScreen
{
    public static readonly AttachedProperty<bool> WatchProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Watch", typeof(OnScreen));

    private static readonly AttachedProperty<bool> WatchedProperty =
        AvaloniaProperty.RegisterAttached<Control, bool>("Watched", typeof(OnScreen));

    static OnScreen() => WatchProperty.Changed.AddClassHandler<Control>((c, e) =>
    {
        // Once for each control: a style can be applied again when its page comes back.
        if (!e.GetNewValue<bool>() || c.GetValue(WatchedProperty)) return;
        c.SetValue(WatchedProperty, true);
        Watch(c);
    });

    public static bool GetWatch(Control c) => c.GetValue(WatchProperty);
    public static void SetWatch(Control c, bool value) => c.SetValue(WatchProperty, value);

    private static void Watch(Control c)
    {
        // Avalonia tells of a control's own IsVisible only, so each one around it is asked too.
        List<Visual> watched = [];
        c.AttachedToVisualTree += (_, _) => Start();
        c.DetachedFromVisualTree += (_, _) => Stop();
        if (c.IsAttachedToVisualTree()) Start();

        void Start()
        {
            Stop();
            watched.AddRange(c.GetSelfAndVisualAncestors());
            foreach (var v in watched) v.PropertyChanged += Changed;
            Update();
        }

        void Stop()
        {
            foreach (var v in watched) v.PropertyChanged -= Changed;
            watched.Clear();
            c.Classes.Set("onScreen", false);
        }

        void Changed(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == Visual.IsVisibleProperty) Update();
        }

        void Update() => c.Classes.Set("onScreen", c.IsEffectivelyVisible);
    }
}
