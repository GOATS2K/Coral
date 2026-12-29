using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace Coral.Desktop.Views;

public partial class PlayOnMenu : UserControl
{
    public PlayOnMenu()
    {
        AvaloniaXamlLoader.Load(this);
        // Opened by mouse, focus stayed on the pill; the first row takes it (once the rows are laid out).
        AttachedToVisualTree += (_, _) => Dispatcher.UIThread.Post(() => Rows().FirstOrDefault()?.Focus(), DispatcherPriority.Loaded);
        // Up and Down wrap within the rows, so the arrows never leave the menu (Escape then still closes it).
        AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
    }

    /// <summary>The enabled device rows, top to bottom.</summary>
    internal List<Button> Rows() =>
        this.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("deviceRow") && b.IsEffectivelyEnabled).ToList();

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        var rows = Rows();
        if (rows.Count == 0) return;
        // The arrows change the volume while its slider has focus, and Tab goes on to and from it.
        var volume = this.GetVisualDescendants().OfType<Controls.Bar>().Any(b => b.IsEffectivelyVisible);
        if (volume && (e.Key == Key.Tab || e.Source is Controls.Bar)) return;
        var at = rows.FindIndex(r => r.IsFocused);
        var next = e.Key switch
        {
            Key.Up or Key.Down => at < 0 ? 0 : (at + (e.Key == Key.Down ? 1 : -1) + rows.Count) % rows.Count,
            Key.Tab when rows.Count == 1 => 0, // one row: Tab cycles back to it
            _ => -1,
        };
        if (next < 0) return;
        var row = rows[next];
        // Focus on the focused row is ignored, so its ring wouldn't show (the one-row banner menu had none):
        // let go of it first.
        if (row.IsFocused) TopLevel.GetTopLevel(this)?.FocusManager?.ClearFocus();
        row.Focus(e.Key == Key.Tab ? NavigationMethod.Tab : NavigationMethod.Directional);
        e.Handled = true;
    }
}
