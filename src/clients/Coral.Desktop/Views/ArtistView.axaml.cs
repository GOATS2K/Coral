using Avalonia;
using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The artist page. It places the small bar: while a release's line has scrolled up under the top bar and its tracks
/// are still on screen, the bar shows that release just under the top bar.
/// </summary>
public partial class ArtistView : UserControl
{
    private ScrollViewer? _scroller;
    private Control? _topBar;
    private Border _mini = null!;

    public ArtistView()
    {
        AvaloniaXamlLoader.Load(this);
        _mini = this.FindControl<Border>("MiniBar")!;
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
        (TopLevel.GetTopLevel(this) as MainWindow)?.SolidTopBar(false);
        _scroller = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnScrolled(object? sender, EventArgs e)
    {
        if (_scroller is null) return;
        var top = _topBar?.Bounds.Height ?? 64;
        ReleaseTracksViewModel? current = null;
        foreach (var block in this.GetVisualDescendants().OfType<ReleaseTracksView>())
        {
            if (block.DataContext is not ReleaseTracksViewModel { Block: true } release || block.FindControl<Border>("Line") is not { } line) continue;
            var lineBottom = line.TranslatePoint(new Point(0, line.Bounds.Height), _scroller)?.Y;
            var blockBottom = block.TranslatePoint(new Point(0, block.Bounds.Height), _scroller)?.Y;
            if (lineBottom < top && blockBottom > top + _mini.Height) { current = release; break; }
        }
        var y = current is null ? null : _scroller.TranslatePoint(new Point(0, top), this)?.Y;
        _mini.IsVisible = y is not null;
        (TopLevel.GetTopLevel(this) as MainWindow)?.SolidTopBar(_mini.IsVisible);
        if (y is not { } at) return;
        if (!ReferenceEquals(_mini.DataContext, current)) _mini.DataContext = current;
        if (_mini.Margin.Top != at) _mini.Margin = new Thickness(0, at, 0, 0);
    }
}
