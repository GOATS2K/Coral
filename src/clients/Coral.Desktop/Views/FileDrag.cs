using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// Dragging tracks, one drag for two places: a playlist (in the sidebar, or the open one's page) takes the tracks, another app (Ableton Live, Explorer)
/// takes the music files, as from Explorer. With a server on another computer they are fetched once the tracks leave the window. From track rows (all picked ones, when the row is picked), a
/// mix's known tunes and the player bar's track. Rows that change places by dragging still do in their list; they go along
/// once the pointer is over the sidebar or out of the window.
/// </summary>
public sealed class FileDrag
{
    private const double Threshold = 8;
    private const double Edge = 40;
    /// <summary>Marks a drag as Coral's own tracks; the tracks themselves stay in <see cref="ShellViewModel.Dragged"/>.</summary>
    private static readonly DataFormat<string> Marker = DataFormat.CreateStringApplicationFormat("coral-tracks");

    /// <summary>For tests: takes the files in place of the system's drag.</summary>
    internal static Action<IReadOnlyList<string>>? Override { get; set; }

    private readonly MainWindow _window;
    private readonly Avalonia.Controls.Grid _frame;
    private readonly Canvas _layer;
    private readonly Border _chip;
    private readonly ScrollViewer _scroller;
    private readonly Border _sidebar;
    private readonly Border _rail;
    /// <summary>Scrolls a long list while the pointer stays near its edge: a still pointer sends nothing on Linux.</summary>
    private readonly DispatcherTimer _edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private DraggedTracks? _pressed;
    private bool _changesPlaces;
    private Point _start;
    private Point _at;
    /// <summary>The files are being looked up, and the button is still down. The system's drag starts after that.</summary>
    private bool _looking;
    /// <summary>What to say once the tracks leave the window: none of their files is there.</summary>
    private string? _missing;
    /// <summary>
    /// Whether tracks of a server on another computer are fetched for other apps. On Linux Avalonia's drag stays inside Coral,
    /// so no app could take them. Tests set it.
    /// </summary>
    internal static bool Fetches { get; set; } = !OperatingSystem.IsLinux();

    /// <summary>The files of the tracks in the hand, since they left the window (a server on another computer). Failed ones are not asked for twice.</summary>
    private DragFetch? _fetch;
    /// <summary>Its files, once all are there. The system's drag starts at the next move: macOS needs a mouse event for it.</summary>
    private IReadOnlyList<string>? _fetched;
    private DataTransfer? _data;
    private DragFetchWindow? _fetchWindow;
    /// <summary>Files that are here already come at once: no chip flashes for them.</summary>
    private readonly DispatcherTimer _showFetch = new() { Interval = TimeSpan.FromMilliseconds(200) };
    /// <summary>The sidebar row under the pointer: a playlist, Favourites or Recently played.</summary>
    private Button? _over;
    /// <summary>The open playlist's page under the pointer, and the place in its list.</summary>
    private PlaylistView? _page;
    private int _place;
    /// <summary>The pointer left a control and is over no other one yet.</summary>
    private bool _left;

    public FileDrag(MainWindow window)
    {
        _window = window;
        _frame = window.FindControl<Avalonia.Controls.Grid>("Frame")!;
        _layer = window.FindControl<Canvas>("DragLayer")!;
        _chip = window.FindControl<Border>("DragChip")!;
        _scroller = window.FindControl<ScrollViewer>("Scroller")!;
        _sidebar = window.FindControl<Border>("Sidebar")!;
        _rail = window.FindControl<Border>("Rail")!;
        _edgeScroll.Tick += (_, _) => ScrollNearEdge();
        _showFetch.Tick += (_, _) => ShowFetch();
        window.AddHandler(InputElement.PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerCaptureLostEvent, (_, _) => LetGo(), RoutingStrategies.Direct);
        window.AddHandler(InputElement.KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        window.AddHandler(DragDrop.DragEnterEvent, OnDragOver);
        window.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        window.AddHandler(DragDrop.DragLeaveEvent, OnDragLeave);
        window.AddHandler(DragDrop.DropEvent, OnDrop);
    }

    private ShellViewModel? Shell => _window.DataContext as ShellViewModel;

    // MARK: The start

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        // Mouse or pen only: on touch a press and hold opens the row menu. With a key held the press picks rows.
        if (e.Pointer.Type == PointerType.Touch || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) return;
        if (Shell is not { Modal: null } shell || e.Source is not Visual source) return;
        _pressed = TracksAt(shell, source);
        _changesPlaces = source.FindAncestorOfType<Button>(includeSelf: true)?.DataContext is TrackRowViewModel { PlaylistTrackId: not null }
                         || source.FindAncestorOfType<NowPlayingPanel>() is not null;
        _start = e.GetPosition(_window);
    }

    private static DraggedTracks? TracksAt(ShellViewModel shell, Visual source)
    {
        if (source.FindAncestorOfType<PlayerBar>() is not null)
        {
            var track = source.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains("menuSource"));
            return track && shell.Player.Current is { } playing ? shell.DragOf(playing.Track) : null;
        }
        // A tune's start time is edited in its row
        if (source.FindAncestorOfType<Button>(includeSelf: true) is not { } button || !button.Classes.Contains("tr") || source.FindAncestorOfType<TextBox>(includeSelf: true) is not null) return null;
        // The Queue page's handle only changes places. A playlist row has one too, and goes by it as by the rest of the row.
        if (button.DataContext is TrackRowViewModel { QueueId: not null } && source.FindAncestorOfType<Border>(includeSelf: true)?.Classes.Contains("handle") == true) return null;
        return button.DataContext switch
        {
            TrackRowViewModel { Gone: false } row when row.Track.Id != Guid.Empty => shell.DragOf(row),
            TuneRowViewModel { Track: { } tune } => shell.DragOf(tune.Track),
            _ => null,
        };
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (_looking)
        {
            e.Handled = true;
            Follow(e.GetPosition(_layer));
            if (!e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) LetGo();
            else FetchOutside(e);
            return;
        }
        if (_pressed is not { } dragged || Shell is not { } shell) return;
        if (!e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) { _pressed = null; return; }
        var at = e.GetPosition(_window);
        if (_changesPlaces
                ? new Rect(_window.ClientSize).Contains(at) && e.GetPosition(_frame).X >= _frame.ColumnDefinitions[0].ActualWidth
                : Math.Abs(at.X - _start.X) < Threshold && Math.Abs(at.Y - _start.Y) < Threshold) return;
        _pressed = null;
        e.Handled = true;
        e.Pointer.Capture(_window); // the row lets go: it doesn't play, and a list stops changing its order
        _window.KeepPick();
        shell.Dragged = dragged;
        _looking = true;
        Follow(e.GetPosition(_layer));
        _edgeScroll.Start();
        // Coral keeps the pointer until the files are there: playlists take the tracks all the same
        if (Fetches && shell.HasDownloads) FetchOutside(e);
        else shell.Guarded(() => Drag(shell, dragged, e)).Forget();
    }

    // MARK: Files from a server on another computer

    /// <summary>Outside the window the files are fetched, and once they are there the system's drag takes them.</summary>
    private void FetchOutside(PointerEventArgs e)
    {
        if (!Fetches || Shell is not { HasDownloads: true, Dragged: { } dragged } shell || Inside(_at)) return;
        if (_fetch is null) shell.Guarded(() => Fetch(shell, dragged)).Forget();
        else if (_data is { } data) shell.Guarded(() => DragFetched(shell, dragged, data, e)).Forget();
    }

    private async Task Fetch(ShellViewModel shell, DraggedTracks dragged)
    {
        var fetch = _fetch = new DragFetch(dragged);
        _showFetch.Start();
        var files = await shell.FetchFiles(fetch, dragged);
        if (_fetch != fetch) return; // let go
        if (files is null)
        {
            HideFetch();
            return;
        }
        var data = await DataOf(files);
        if (_fetch == fetch) (_data, _fetched) = (data, files);
    }

    private async Task DragFetched(ShellViewModel shell, DraggedTracks dragged, DataTransfer data, PointerEventArgs e)
    {
        try
        {
            HideFetch();
            if (Override is { } fake) fake(_fetched!);
            else await SystemDrag(data, e);
        }
        finally
        {
            if (ReferenceEquals(shell.Dragged, dragged)) End(shell);
            e.Pointer.Capture(null);
        }
    }

    private void ShowFetch()
    {
        _showFetch.Stop();
        if (_fetch is null) return;
        _fetchWindow = new DragFetchWindow { DataContext = _fetch };
        MoveFetch();
        if (!Inside(_at)) _fetchWindow.Show(_window);
    }

    private void MoveFetch()
    {
        if (_fetchWindow is not { } chip) return;
        chip.Position = _layer.PointToScreen(_at + DragFetchWindow.FromPointer);
        if (Inside(_at)) chip.Hide();
        else if (!chip.IsVisible) chip.Show(_window);
    }

    private void HideFetch()
    {
        _showFetch.Stop();
        _fetchWindow?.Close();
        _fetchWindow = null;
    }

    /// <summary>The button is up, or the system took the pointer. No playlist is under it, or OnRelease would have come first.</summary>
    private void LetGo()
    {
        if (!_looking || Shell is not { } shell) return;
        var fetch = _fetch;
        End(shell);
        if (fetch is null) return;
        if (Inside(_at)) fetch.Stop.Cancel();
        else if (!fetch.Failed) shell.KeepFetching(fetch);
    }

    /// <summary>Let go while the files are looked up: a playlist takes the tracks all the same. Later the drop does this.</summary>
    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        _pressed = null;
        if (!_looking || Shell is not { Dragged: { } dragged } shell) return;
        e.Handled = true;
        Drop(shell, dragged);
        LetGo();
        e.Pointer.Capture(null);
    }

    /// <summary>Escape while the files are looked up. Later the system's drag takes it.</summary>
    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (!_looking || e.Key != Key.Escape || Shell is not { } shell) return;
        _fetch?.Stop.Cancel();
        End(shell);
        e.Handled = true;
    }

    private async Task Drag(ShellViewModel shell, DraggedTracks dragged, PointerEventArgs e)
    {
        try
        {
            var data = new DataTransfer();
            // Without files here (a server on another machine) only playlists take the tracks
            if (shell.CanShowFiles)
            {
                var tracks = await dragged.Tracks();
                var files = await shell.FilesOf(tracks);
                // Let go before the files were there: a drag started now would drop them at once
                if (!Held()) return;
                if (files.Count == 0) _missing = tracks.Count == 1 ? "Can’t find this file." : "Can’t find these files.";
                else if (Override is { } fake)
                {
                    fake(files);
                    return;
                }
                else data = await DataOf(files);
                if (!Held()) return;
                if (!Inside(_at)) SayMissing(shell);
            }
            await SystemDrag(data, e);
        }
        finally
        {
            if (Held())
            {
                End(shell);
                e.Pointer.Capture(null);
            }
        }

        // Another drag can have started while this one still looked for its files
        bool Held() => ReferenceEquals(shell.Dragged, dragged);
    }

    /// <summary>
    /// On the first file, when there is one: macOS drags each item as a thing of its own, and Finder takes none of them when one is no file.
    /// </summary>
    internal static void Mark(DataTransfer data)
    {
        if (data.Items.Count > 0) data.Items[0].Set(Marker, "tracks");
        else data.Add(DataTransferItem.Create(Marker, "tracks"));
    }

    private async Task<DataTransfer> DataOf(IReadOnlyList<string> files)
    {
        var data = new DataTransfer();
        foreach (var path in files)
        {
            if (await _window.StorageProvider.TryGetFileFromPathAsync(path) is { } file) data.Add(DataTransferItem.CreateFile(file));
        }
        return data;
    }

    private Task SystemDrag(DataTransfer data, PointerEventArgs e)
    {
        Mark(data);
        _looking = false;
        // Only while Coral's tracks are dragged: files from other apps still find no place to drop on the window
        DragDrop.SetAllowDrop(_window, true);
        // Only ever a copy, so no app moves the music out of its folder
        return DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
    }

    private void End(ShellViewModel shell)
    {
        _looking = false;
        HideFetch();
        (_fetch, _fetched, _data) = (null, null, null);
        _missing = null;
        _left = false;
        _window.ClearValue(DragDrop.AllowDropProperty);
        _edgeScroll.Stop();
        Light(null);
        OverPage(null);
        shell.Dragged = null;
    }

    private void SayMissing(ShellViewModel shell)
    {
        if (_missing is not { } text) return;
        _missing = null;
        shell.ShowToast(new ToastViewModel(null, text, null));
    }

    // MARK: Over the window

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (Shell is not { Dragged: not null } shell || !e.DataTransfer.Contains(Marker)) return;
        _left = false;
        Follow(e.GetPosition(_layer));
        // The system only sends a drop where an effect is allowed, so also Favourites allows it, to say no
        e.DragEffects = _over is null && _page is null || shell.Offline ? DragDropEffects.None : DragDropEffects.Copy;
    }

    /// <summary>
    /// Out of the window the chip goes, no row is lit, and a missing file is said. Going from one control to the next is a leave too, with its enter in the same
    /// step: only a leave that stays one counts, or the ring would flicker and the offline toast repeat.
    /// </summary>
    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        _left = true;
        Dispatcher.UIThread.Post(() =>
        {
            // Escape is a leave as well, and has ended the drag by now
            if (!_left || Shell is not { Dragged: not null } shell) return;
            _chip.Opacity = 0;
            Light(null);
            OverPage(null);
            SayMissing(shell);
        }, DispatcherPriority.Background);
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (Shell is not { Dragged: { } dragged } shell || !e.DataTransfer.Contains(Marker)) return;
        Follow(e.GetPosition(_layer));
        Drop(shell, dragged);
    }

    private void Drop(ShellViewModel shell, DraggedTracks dragged)
    {
        if (_over is { } row) shell.DropOn(row.DataContext as SidebarPlaylist, dragged);
        else if (_page is not null) shell.DropOnPage(_place, dragged);
    }

    /// <summary>The chip goes along inside the window, and the row under the pointer lights, or the line shows the place in the open playlist.</summary>
    private void Follow(Point at)
    {
        _at = at;
        _chip.Opacity = Inside(at) ? 1 : 0;
        Canvas.SetLeft(_chip, at.X + 12);
        Canvas.SetTop(_chip, at.Y + 12);
        MoveFetch();
        var under = Under();
        var button = under?.FindAncestorOfType<Button>(includeSelf: true);
        Light(button?.Classes.Contains("pl") == true ? button : null);
        var onPage = _over is null && under is not null && _scroller.IsVisualAncestorOf(under) && Shell is { Dragged: { } dragged } shell && shell.PageTakes(dragged);
        OverPage(onPage ? _scroller.GetVisualDescendants().OfType<PlaylistView>().FirstOrDefault() : null);
        if (_page is { } page && page.FindControl<ItemsControl>("Rows") is { } rows && _layer.TranslatePoint(at, rows) is { } place) _place = page.ShowDrop(place.Y);
    }

    private void OverPage(PlaylistView? page)
    {
        if (page != _page) _page?.HideDrop();
        _page = page;
    }

    private bool Inside(Point at) => new Rect(_layer.Bounds.Size).Contains(at);

    private Visual? Under() => _layer.TranslatePoint(_at, _window) is { } at ? _window.InputHitTest(at) as Visual : null;

    private void Light(Button? row)
    {
        if (row == _over) return;
        if (_over?.DataContext is SidebarPlaylist before) before.IsDropTarget = false;
        if (_over is not null) ShowName(_over, false);
        _over = row;
        if (row is null || Shell is not { } shell) return;
        ShowName(row, true);
        if (shell.Offline) shell.ShowOfflinePlaylistChange();
        else if (row.DataContext is SidebarPlaylist playlist) playlist.IsDropTarget = true;
    }

    /// <summary>The rail shows only a row's picture: its name shows beside it, level with its top, clear of the chip.</summary>
    private static void ShowName(Button row, bool show)
    {
        if (!row.Classes.Contains("railTile")) return;
        if (show) ToolTip.SetVerticalOffset(row, -row.Bounds.Height / 2 * Zoom.Shared.Value);
        else row.ClearValue(ToolTip.VerticalOffsetProperty);
        ToolTip.SetIsOpen(row, show);
    }

    /// <summary>Near the top or bottom of the playlists, or of the open one's page, they scroll (faster the nearer the edge), and another row comes under the pointer.</summary>
    private void ScrollNearEdge()
    {
        if ((_page is not null ? _scroller : SidebarScroller()) is not { } list || _layer.TranslatePoint(_at, list) is not { Y: var y }) return;
        var h = list.Bounds.Height;
        var step = y < Edge ? -(Edge - y) / 4 : y > h - Edge ? (y - (h - Edge)) / 4 : 0;
        var to = Math.Clamp(list.Offset.Y + step, 0, Math.Max(0, list.Extent.Height - list.Viewport.Height));
        if (to == list.Offset.Y) return;
        list.Offset = new Vector(0, to);
        list.UpdateLayout();
        Follow(_at);
    }

    /// <summary>
    /// What scrolls in the sidebar or the rail at the pointer: the list of playlists, or in a very low rail all its items. By place: between two rows
    /// the pointer is over none, and the list goes on.
    /// </summary>
    private ScrollViewer? SidebarScroller() => _left ? null : new[] { _sidebar, _rail }.Where(bar => bar.IsEffectivelyVisible)
        .SelectMany(bar => bar.GetVisualDescendants()).OfType<ScrollViewer>()
        .FirstOrDefault(s => s.Extent.Height > s.Viewport.Height && _layer.TranslatePoint(_at, s) is { } at && new Rect(s.Bounds.Size).Contains(at));
}
