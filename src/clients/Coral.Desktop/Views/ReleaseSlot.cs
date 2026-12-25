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
/// the release (<see cref="ReleaseTracksView"/>) within 1,200 of the window and loads its tracks within 2,400.
/// </summary>
public sealed class ReleaseSlot : Decorator
{
    private const double DrawAhead = 1200;
    private const double LoadAhead = 2400;

    private readonly Border _box = new();
    private ReleaseTracksView? _view;
    private Rect _viewport;

    public ReleaseSlot()
    {
        Child = _box;
        EffectiveViewportChanged += (_, e) =>
        {
            _viewport = e.EffectiveViewport;
            Update();
        };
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
        if (Within(LoadAhead) && this.FindAncestorOfType<ArtistView>()?.DataContext is ArtistPageViewModel page) page.LoadBlock(release).Forget();
        var draw = Within(DrawAhead);
        if (draw && Child != _view)
        {
            _view ??= new ReleaseTracksView();
            _view.DataContext = release;
            Child = _view;
        }
        else if (!draw && Child == _view && _view is not null && !_view.IsKeyboardFocusWithin)
        {
            _box.Height = BoxHeight();
            Child = _box;
        }
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = base.ArrangeOverride(finalSize);
        if (Child == _view && Release is { } r && finalSize.Height > 0)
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
