using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// A release in the artist page's list. Out of reach it is one empty box of the release's height (the height it had
/// when drawn, else the one its tracks give), so the page has its real length and Back finds the same place. It draws
/// the release (<see cref="ReleaseTracksView"/>) within 1,200 of the window and loads its tracks within 2,400. Out of
/// reach again it hides the release and keeps it: showing it again costs far less than drawing it anew.
/// </summary>
public sealed class ReleaseSlot : Panel
{
    private const double DrawAhead = 1200;
    private const double LoadAhead = 2400;

    private readonly Border _box = new();
    private ReleaseTracksView? _view;
    private ArtistView? _page;
    private Rect _viewport;

    public ReleaseSlot()
    {
        Children.Add(_box);
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            Update();
        };
    }

    /// <summary>The release on the page, or null while the empty box stands for it.</summary>
    internal ReleaseTracksView? Drawn => _view is { IsVisible: true } ? _view : null;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _page = this.FindAncestorOfType<ArtistView>();
        _page?.Add(this);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _page?.Remove(this);
        _page = null;
        base.OnDetachedFromVisualTree(e);
    }

    private ReleaseTracksViewModel? Release => DataContext as ReleaseTracksViewModel;

    /// <summary>Whether the window, grown by <paramref name="ahead"/> up and down, reaches this release.</summary>
    private bool Within(double ahead) =>
        _viewport.Height > 0 && _viewport.Bottom + ahead > 0 && _viewport.Top - ahead < Math.Max(Bounds.Height, 1);

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_view is not null) _view.DataContext = Release;
        _box.Height = BoxHeight();
        Update();
    }

    /// <summary>The drawn height at this width, else the one the tracks give.</summary>
    private double BoxHeight() =>
        Release is not { } r ? 0 : r.Drawn is { } d && Math.Abs(d.Width - Bounds.Width) < 0.5 ? d.Height : r.Estimated;

    private void Update()
    {
        if (Release is not { } release) return;
        if (Within(LoadAhead) && _page?.DataContext is ArtistPageViewModel page) page.LoadBlock(release).Forget();
        var draw = Within(DrawAhead);
        if (draw && Drawn is null)
        {
            if (_view is null) Children.Add(_view = new ReleaseTracksView { DataContext = release });
            Show(true);
        }
        else if (!draw && Drawn is { IsKeyboardFocusWithin: false })
        {
            _box.Height = BoxHeight();
            Show(false);
        }
    }

    private void Show(bool drawn)
    {
        _view!.IsVisible = drawn;
        _box.IsVisible = !drawn;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (Drawn is not null && Release is { } r && finalSize.Height > 0)
        {
            var before = r.Drawn?.Height ?? r.Estimated;
            r.Drawn = new DrawnSize(finalSize.Height, finalSize.Width);
            // Drawn above the window (scrolling up into a release with a title on two lines): the page moves by the
            // difference, so what is on screen stays where it is.
            var delta = finalSize.Height - before;
            if (Math.Abs(delta) > 0.5 && _viewport.Top >= finalSize.Height && this.FindAncestorOfType<ScrollViewer>() is { } scroller)
                scroller.Offset = new Vector(scroller.Offset.X, scroller.Offset.Y + delta);
        }
        return size;
    }
}
