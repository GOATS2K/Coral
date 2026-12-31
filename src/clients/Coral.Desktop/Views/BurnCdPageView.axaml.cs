using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>The Burn to CD page. Its right column stays in view while the tracks scroll.</summary>
public partial class BurnCdPageView : UserControl
{
    private const double Narrow = 760;
    private const double RowHeight = 52;
    private readonly TranslateTransform _held = new();
    private ScrollViewer? _scroller;
    private Control? _topBar;
    private CancellationTokenSource? _shown;

    public BurnCdPageView()
    {
        InitializeComponent();
        Side.RenderTransform = _held;
        Body.SizeChanged += (_, e) => Body.Classes.Set("narrow", e.NewSize.Width < Narrow);
    }

    /// <summary>The CD that shows, while the page does.</summary>
    private BurnCd? _cd;

    private void OnDrive(object? sender, RoutedEventArgs e) => Show(sender, _cd?.DriveMenu());
    private void OnSpeed(object? sender, RoutedEventArgs e) => Show(sender, _cd?.SpeedMenu());

    private static void Show(object? sender, IReadOnlyList<MenuEntry>? menu)
    {
        if (sender is Control anchor && menu is not null) MenuHost.Show(anchor, menu, atPointer: false);
    }

    protected override void OnLoaded(RoutedEventArgs e)
    {
        base.OnLoaded(e);
        _topBar = (TopLevel.GetTopLevel(this) as Window)?.FindControl<Control>("TopBar");
        _scroller = this.FindAncestorOfType<ScrollViewer>();
        if (_scroller is not null) _scroller.ScrollChanged += OnScroll;
        Follow((DataContext as BurnCdPageViewModel)?.Cd);
    }

    /// <summary>Back and forward between two of these pages keep the view.</summary>
    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (IsLoaded) Follow((DataContext as BurnCdPageViewModel)?.Cd);
    }

    private void Follow(BurnCd? cd)
    {
        if (cd == _cd) return;
        _shown?.Cancel();
        if (_cd is not null) _cd.Rows.CollectionChanged -= OnAdded;
        _cd = cd;
        if (cd is null) return;
        cd.Rows.CollectionChanged += OnAdded;
        _shown = new CancellationTokenSource();
        cd.Watch(_shown.Token).Forget();
    }

    protected override void OnUnloaded(RoutedEventArgs e)
    {
        Follow(null);
        if (_scroller is not null) _scroller.ScrollChanged -= OnScroll;
        _scroller = null;
        base.OnUnloaded(e);
    }

    /// <summary>A track joined the list above the search: the page scrolls on by its row, so the results stay under the mouse.</summary>
    private void OnAdded(object? sender, NotifyCollectionChangedEventArgs e) => Dispatcher.UIThread.Post(() =>
    {
        if (_scroller is { } scroller) scroller.Offset += new Vector(0, RowHeight);
    }, DispatcherPriority.Loaded);

    private void OnScroll(object? sender, ScrollChangedEventArgs e)
    {
        if (_scroller is not { } scroller || Body.TranslatePoint(default, scroller) is not { } at) return;
        var top = (_topBar?.Bounds.Height ?? 0) + 16;
        var fits = !Body.Classes.Contains("narrow") && Side.Bounds.Height + top <= scroller.Viewport.Height;
        _held.Y = fits ? Math.Clamp(top - at.Y, 0, Math.Max(0, Body.Bounds.Height - Side.Bounds.Height)) : 0;
    }
}
