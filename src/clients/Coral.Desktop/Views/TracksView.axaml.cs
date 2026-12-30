using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class TracksView : UserControl
{
    public TracksView()
    {
        AvaloniaXamlLoader.Load(this);
        // A row that scrolls into view loads its page of the list.
        this.FindControl<ItemsControl>("Rows")!.ContainerPrepared += (_, e) => (DataContext as TracksPageViewModel)?.Shown(e.Index);
    }

    /// <summary>
    /// A panel's left edge lines up with its chip: it opens further left by the room for its shadow, in the window's
    /// pixels. In a short window its list is shorter and scrolls.
    /// </summary>
    private void Place(object? flyout)
    {
        var zoom = Zoom.Shared.Value;
        ((Flyout)flyout!).HorizontalOffset = -24 * zoom;
        var height = TopLevel.GetTopLevel(this)!.ClientSize.Height / zoom;
        this.FindControl<ScrollViewer>("KeyList")!.MaxHeight = Math.Min(468, height - 430);
        this.FindControl<ScrollViewer>("StartList")!.MaxHeight = Math.Min(416, height / 2);
    }

    private MixFilter Filter => ((TracksPageViewModel)DataContext!).Filter;

    private void OnStartOpening(object? sender, EventArgs e)
    {
        Place(sender);
        Filter.OpenStart();
    }

    private void OnKeyOpening(object? sender, EventArgs e)
    {
        Place(sender);
        Filter.OpenKey();
    }

    private void OnBpmOpening(object? sender, EventArgs e)
    {
        Place(sender);
        Filter.OpenBpm();
    }

    private void OnStartOpened(object? sender, EventArgs e) => this.FindControl<TextBox>("StartFind")!.Focus();

    /// <summary>A choice closes its panel, once the button's command has run: a closed panel's buttons have none.</summary>
    private void OnPicked(object? sender, RoutedEventArgs e)
    {
        var panel = ((Control)sender!).FindLogicalAncestorOfType<Popup>();
        Dispatcher.UIThread.Post(() => panel?.Close());
    }

    private void OnSort(object? sender, RoutedEventArgs e) => (TopLevel.GetTopLevel(this) as MainWindow)?.ShowSortMenu((Control)sender!);
}
