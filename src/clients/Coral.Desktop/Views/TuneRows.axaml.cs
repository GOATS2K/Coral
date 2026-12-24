using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>A tracklist's rows. Beside the player the row of the tune that plays stays in view.</summary>
public partial class TuneRows : UserControl
{
    private TracklistViewModel? _list;

    public TuneRows()
    {
        AvaloniaXamlLoader.Load(this);
        DataContextChanged += (_, _) =>
        {
            if (_list is not null) _list.Moved -= OnMoved;
            _list = DataContext as TracklistViewModel;
            if (_list is { Follows: true }) _list.Moved += OnMoved;
        };
        // The time field: Enter and leaving it save, Esc leaves it, the arrows move it by a second (Shift: ten).
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(LostFocusEvent, (_, e) => { if (Field(e.Source) is { } row) row.SaveTime(); });
        AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is not Button { DataContext: TuneRowViewModel { IsEditing: true } } time || !time.Classes.Contains("tuneTime")) return;
            var field = (time.Parent as Panel)?.Children.OfType<TextBox>().FirstOrDefault();
            Dispatcher.UIThread.Post(() =>
            {
                field?.Focus();
                field?.SelectAll();
            });
        }, handledEventsToo: true);
    }

    private static TuneRowViewModel? Field(object? source) => source is TextBox { DataContext: TuneRowViewModel { IsEditing: true } row } ? row : null;

    private static void OnKey(object? sender, KeyEventArgs e)
    {
        if (Field(e.Source) is not { } row) return;
        switch (e.Key)
        {
            case Key.Enter: row.SaveTime(); break;
            case Key.Escape: row.IsEditing = false; break;
            case Key.Up or Key.Down: row.Nudge((e.Key == Key.Up ? 1 : -1) * (e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 10 : 1)); break;
            default: return;
        }
        e.Handled = true;
    }

    private void OnMoved(TuneRowViewModel row) => Dispatcher.UIThread.Post(() =>
    {
        var items = this.FindControl<ItemsControl>("Items")!;
        if (items.ContainerFromItem(row) is not { } container || this.FindAncestorOfType<ScrollViewer>() is not { } scroller) return;
        var top = container.TranslatePoint(default, scroller)?.Y ?? 0;
        scroller.Offset = scroller.Offset.WithY(Math.Max(0, scroller.Offset.Y + top - (scroller.Viewport.Height - container.Bounds.Height) / 2));
    }, DispatcherPriority.Loaded);
}
