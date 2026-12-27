using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The artist page. It places two bars just under the top bar, inside the scroller (so the scroll bar stays above them
/// and keeps its clicks): the pill bar, once the pills have scrolled up under the top bar, and under it the small bar,
/// while a release's line has scrolled up and its tracks are still on screen.
/// </summary>
public partial class ArtistView : UserControl
{
    private ScrollViewer? _scroller;
    private Control? _topBar;
    private readonly Border _mini;
    private readonly Border _pillBar;
    private readonly Control _pills;
    private readonly Control _heading;
    private ArtistPageViewModel? _page;
    private readonly HashSet<ReleaseSlot> _slots = [];

    /// <summary>The releases on the page, so a scroll needn't search the whole page for them.</summary>
    internal void Add(ReleaseSlot slot) => _slots.Add(slot);
    internal void Remove(ReleaseSlot slot) => _slots.Remove(slot);

    public ArtistView()
    {
        AvaloniaXamlLoader.Load(this);
        _mini = this.FindControl<Border>("MiniBar")!;
        _pillBar = this.FindControl<Border>("PillBar")!;
        _pills = this.FindControl<Control>("Pills")!;
        _heading = this.FindControl<Control>("DiscographyHeading")!;
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_page is not null) _page.Regrouped -= KeepPills;
        _page = DataContext as ArtistPageViewModel;
        if (_page is not null) _page.Regrouped += KeepPills;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        _topBar = TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.Name == "TopBar");
        if (_scroller is not null) _scroller.ScrollChanged += OnScrolled;
        LayoutUpdated += OnScrolled;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_scroller is not null) _scroller.ScrollChanged -= OnScrolled;
        LayoutUpdated -= OnScrolled;
        // Off the tree already: GetTopLevel(this) gives null here
        (e.Root as MainWindow)?.SolidTopBar(false);
        _scroller = null;
        base.OnDetachedFromVisualTree(e);
    }

    private double TopBarHeight => _topBar?.Bounds.Height ?? 64;

    /// <summary>Where a control's top is in the scroller's window (0: the window's top edge).</summary>
    private double? TopInWindow(Control c) => _scroller is null ? null : c.TranslatePoint(default, _scroller)?.Y;

    /// <summary>Whether the pills have scrolled up to the top bar's edge or under it, so the pill bar shows (in their place
    /// at the edge).</summary>
    private bool PillsUnder() =>
        _page is { HasFilters: true } && _pills.Bounds.Height > 0 && TopInWindow(_pills) is { } y && y < TopBarHeight + 0.5;

    private void OnScrolled(object? sender, EventArgs e)
    {
        if (_scroller is null) return;
        GoToDiscography();
        var top = TopBarHeight;
        var at = _scroller.TranslatePoint(new Point(0, top), this)?.Y;
        var pills = at is not null && PillsUnder();
        Place(_pillBar, pills ? at : null);
        // The small bar goes under the pill bar.
        var under = top + (pills ? _pillBar.Height : 0);
        ReleaseTracksViewModel? current = null;
        foreach (var block in _slots.Select(s => s.Drawn).OfType<ReleaseTracksView>())
        {
            if (block.DataContext is not ReleaseTracksViewModel release || block.FindControl<Border>("Line") is not { } line) continue;
            var lineBottom = line.TranslatePoint(new Point(0, line.Bounds.Height), _scroller)?.Y;
            var blockBottom = block.TranslatePoint(new Point(0, block.Bounds.Height), _scroller)?.Y;
            if (lineBottom < under && blockBottom > under + _mini.Height) { current = release; break; }
        }
        if (current is not null && !ReferenceEquals(_mini.DataContext, current)) _mini.DataContext = current;
        Place(_mini, current is null ? null : at + (pills ? _pillBar.Height : 0));
        (TopLevel.GetTopLevel(this) as MainWindow)?.SolidTopBar(_mini.IsVisible || _pillBar.IsVisible);
    }

    /// <summary>Shows a bar at this height on the page, or hides it (null).</summary>
    private static void Place(Border bar, double? y)
    {
        bar.IsVisible = y is not null;
        if (y is { } at && bar.Margin.Top != at) bar.Margin = new Thickness(0, at, 0, 0);
    }

    /// <summary>
    /// A pill, the sort or the view made the sections again. With the pill bar showing, the page scrolls so the pills
    /// stay where they are on screen: the new list starts under the pill bar.
    /// </summary>
    private void KeepPills()
    {
        // Only while the pill bar shows, from a layout that has the pills in place.
        if (!_pillBar.IsVisible || !PillsUnder()) return;
        Dispatcher.UIThread.Post(() =>
        {
            if (_scroller is null || TopInWindow(_pills) is not { } y) return;
            _scroller.Offset = new Vector(_scroller.Offset.X, Math.Max(0, _scroller.Offset.Y + y - TopBarHeight));
        }, DispatcherPriority.Loaded);
    }

    /// <summary>Opened from the album page's See discography: once the releases show, the Discography heading goes to the top.</summary>
    private void GoToDiscography()
    {
        if (_page is not { AtDiscography: true, HasReleases: true } || _scroller is null) return;
        _page.AtDiscography = false;
        Dispatcher.UIThread.Post(() =>
        {
            if (_scroller is null || TopInWindow(_heading) is not { } now) return;
            _scroller.Offset = new Vector(_scroller.Offset.X, Math.Max(0, _scroller.Offset.Y + now - TopBarHeight - 24));
        }, DispatcherPriority.Loaded);
    }
}
