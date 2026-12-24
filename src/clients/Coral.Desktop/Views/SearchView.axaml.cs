using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class SearchView : UserControl
{
    public SearchView()
    {
        AvaloniaXamlLoader.Load(this);
        // Recent searches: Up and Down move between rows (Up on the first goes back to the search field); Delete
        // removes the focused row, and focus moves to the row that takes its place.
        this.FindControl<ItemsControl>("RecentRows")!.AddHandler(KeyDownEvent, OnRecentKey, RoutingStrategies.Tunnel);
        // With the rail: Down in the page's own empty field goes on to the first recent row, as in the sidebar's.
        var field = this.FindControl<TextBox>("PageSearchBox")!;
        field.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key != Key.Down || e.KeyModifiers != KeyModifiers.None || !string.IsNullOrEmpty(field.Text)) return;
            FocusFirstRow(this);
            e.Handled = true;
        }, RoutingStrategies.Tunnel);
        // A row that scrolls into view loads its page of the matches.
        TrackList.ContainerPrepared += (_, e) => (DataContext as SearchPageViewModel)?.Shown(e.Index);
        CardList.CardShown += at => (DataContext as SearchPageViewModel)?.Shown(at);
    }

    private ItemsControl TrackList => this.FindControl<ItemsControl>("MatchRows")!;
    private CardGrid CardList => this.FindControl<CardGrid>("MatchCards")!;

    private SearchPageViewModel? _page;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        Follow(DataContext as SearchPageViewModel);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        Follow(null);
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (this.IsAttachedToVisualTree()) Follow(DataContext as SearchPageViewModel);
    }

    /// <summary>The page on screen: another list starts at the top, and rows that changed in place load again.</summary>
    private void Follow(SearchPageViewModel? page)
    {
        if (_page == page) return;
        if (_page is not null)
        {
            _page.ToTop -= ToTop;
            _page.RowsReplaced -= LoadShown;
        }
        _page = page;
        if (page is null) return;
        page.ToTop += ToTop;
        page.RowsReplaced += LoadShown;
    }

    private void ToTop()
    {
        if (this.FindAncestorOfType<ScrollViewer>() is { } scroller) scroller.Offset = default;
    }

    private void LoadShown()
    {
        foreach (var row in TrackList.GetRealizedContainers().ToList())
            if (TrackList.IndexFromContainer(row) is >= 0 and var i) _page?.Shown(i);
        foreach (var at in CardList.ShownCards) _page?.Shown(at);
    }

    private List<Button> Rows() =>
        this.FindControl<ItemsControl>("RecentRows")!.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("recent")).ToList();

    private void OnRecentKey(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != KeyModifiers.None) return;
        var rows = Rows();
        var at = rows.FindIndex(r => r.IsFocused);
        if (at < 0) return;
        switch (e.Key)
        {
            case Key.Down when at < rows.Count - 1:
                rows[at + 1].Focus(NavigationMethod.Directional);
                break;
            case Key.Up when at > 0:
                rows[at - 1].Focus(NavigationMethod.Directional);
                break;
            case Key.Up:
                (TopLevel.GetTopLevel(this) as MainWindow)?.FocusSearchField();
                break;
            case Key.Delete:
                if (rows[at].DataContext is not RecentSearchRowViewModel row) return;
                row.RemoveCommand.Execute(null);
                Dispatcher.UIThread.Post(() =>
                {
                    var left = Rows();
                    if (left.Count > 0) left[Math.Min(at, left.Count - 1)].Focus(NavigationMethod.Directional);
                    else (TopLevel.GetTopLevel(this) as MainWindow)?.FocusSearchField();
                }, DispatcherPriority.Loaded);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    /// <summary>Down in the empty search field: the first recent row, once the page has drawn it.</summary>
    public static void FocusFirstRow(Visual root) =>
        Dispatcher.UIThread.Post(() =>
        {
            var view = root.GetVisualDescendants().OfType<SearchView>().FirstOrDefault();
            view?.Rows().FirstOrDefault()?.Focus(NavigationMethod.Directional);
        }, DispatcherPriority.Loaded);
}
