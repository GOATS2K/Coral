using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class SignInView : UserControl
{
    /// <summary>Enter went down and has not come up: further presses are the key's repeats.</summary>
    private bool _enterHeld;

    public SignInView()
    {
        AvaloniaXamlLoader.Load(this);
        WindowDrag.Attach(this.FindControl<Panel>("DragArea")!);
        // Typing and pasting, told apart from text that code puts in the fields.
        var fields = this.FindControl<Border>("Fields")!;
        fields.AddHandler(TextInputEvent, (_, _) => Typed(), RoutingStrategies.Tunnel);
        fields.AddHandler(TextBox.PastingFromClipboardEvent, (_, _) => Typed());
        var card = this.FindControl<Border>("LocalCard")!;
        card.PropertyChanged += (_, e) =>
        {
            // After the bindings that show and hide the fields have run.
            if (e.Property == IsVisibleProperty) Dispatcher.UIThread.Post(() => MoveFocus(toSignIn: card.IsVisible));
        };
        AttachedToVisualTree += (_, _) =>
        {
            this.FindControl<TextBox>("ServerBox")?.Focus();
            if (TopLevel.GetTopLevel(this) is not { } window) return;
            window.AddHandler(KeyDownEvent, OnWindowKeyDown, RoutingStrategies.Tunnel);
            window.AddHandler(KeyUpEvent, OnWindowKeyUp, RoutingStrategies.Tunnel, handledEventsToo: true);
            if (window is Window w) w.Deactivated += (_, _) => _enterHeld = false;
        };
    }

    private void Typed() => (DataContext as SignInViewModel)?.Typed();

    /// <summary>
    /// The card and the fields change places. When what had the focus went away, the focus goes to what took its place.
    /// The button that brings the fields back hands it to Username too.
    /// </summary>
    private void MoveFocus(bool toSignIn)
    {
        if (!IsEffectivelyVisible) return;
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;
        var kept = focused is not (null or TopLevel) && focused is { IsEffectivelyVisible: true, IsEffectivelyEnabled: true };
        if (kept && (toSignIn || focused!.Name != "OtherWayButton")) return;
        if (toSignIn) this.FindControl<Button>("SubmitButton")!.Focus();
        else this.FindControl<TextBox>("SignInUsernameBox")!.Focus();
    }

    /// <summary>
    /// Sign in is the window's default button, so Enter held down on Sign out would press it as soon as the server
    /// answers. Here the repeats of a held Enter do nothing.
    /// </summary>
    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        if (_enterHeld && IsEffectivelyVisible) e.Handled = true;
        _enterHeld = true;
    }

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _enterHeld = false;
    }
}
