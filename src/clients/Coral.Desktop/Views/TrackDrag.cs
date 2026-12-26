using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// Dragging tracks onto a playlist in the sidebar, with Avalonia's own drag and drop: from track rows (all picked ones,
/// when the row is picked), a mix's known tunes, and the player bar's title and cover. Rows that change places by
/// dragging still do in their list; they can go to a playlist once the pointer is over the sidebar.
/// </summary>
public sealed class TrackDrag
{
    private const double Threshold = 8;
    private const double Edge = 40;
    /// <summary>Marks a drag as Coral's own tracks; the tracks themselves stay in <see cref="ShellViewModel.Dragged"/>.</summary>
    private static readonly DataFormat<string> Marker = DataFormat.CreateStringApplicationFormat("coral-tracks");

    private readonly MainWindow _window;
    private readonly Avalonia.Controls.Grid _frame;
    private readonly Canvas _layer;
    private readonly Border _chip;
    private readonly Button _railItem;
    /// <summary>Scrolls a long list while the pointer stays near its edge: a still pointer sends nothing on Linux.</summary>
    private readonly DispatcherTimer _edgeScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };

    private DraggedTracks? _pressed;
    private bool _changesPlaces;
    private Point _start;
    private Point _at;
    /// <summary>The sidebar row under the pointer: a playlist, Favourites or Recently played.</summary>
    private Button? _over;
    /// <summary>The pointer left a control and is over no other one yet.</summary>
    private bool _left;

    public TrackDrag(MainWindow window)
    {
        _window = window;
        _frame = window.FindControl<Avalonia.Controls.Grid>("Frame")!;
        _layer = window.FindControl<Canvas>("DragLayer")!;
        _chip = window.FindControl<Border>("DragChip")!;
        _railItem = window.FindControl<Button>("RailPlaylistsItem")!;
        _edgeScroll.Tick += (_, _) => ScrollNearEdge();
        window.AddHandler(InputElement.PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerReleasedEvent, (_, _) => _pressed = null, RoutingStrategies.Tunnel, handledEventsToo: true);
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
        // A tune's start time is edited in its row
        if (source.FindAncestorOfType<Button>(includeSelf: true) is not { } button || source.FindAncestorOfType<TextBox>(includeSelf: true) is not null) return null;
        if ((button.Name is "CoverButton" or "TitleButton") && button.FindAncestorOfType<PlayerBar>() is not null) return shell.Player.Current is { } playing ? shell.DragOf(playing.Track) : null;
        if (!button.Classes.Contains("tr")) return null;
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
        if (_pressed is not { } dragged || Shell is not { } shell) return;
        if (!e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) { _pressed = null; return; }
        var at = e.GetPosition(_window);
        if (_changesPlaces
                ? e.GetPosition(_frame).X >= _frame.ColumnDefinitions[0].ActualWidth
                : Math.Abs(at.X - _start.X) < Threshold && Math.Abs(at.Y - _start.Y) < Threshold) return;
        _pressed = null;
        e.Handled = true;
        shell.Guarded(() => Drag(shell, dragged, e)).Forget();
    }

    private async Task Drag(ShellViewModel shell, DraggedTracks dragged, PointerEventArgs e)
    {
        try
        {
            shell.Dragged = dragged;
            Follow(e.GetPosition(_layer));
            _edgeScroll.Start();
            // Only while tracks are dragged: files from other apps still find no place to drop on the window
            DragDrop.SetAllowDrop(_window, true);
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(Marker, "tracks"));
            // It takes the pointer: the row doesn't play, and a list stops changing its order
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy | DragDropEffects.Link);
        }
        finally
        {
            _window.ClearValue(DragDrop.AllowDropProperty);
            _edgeScroll.Stop();
            Light(null);
            shell.RailPlaylistsOpen = false;
            shell.Dragged = null;
        }
    }

    // MARK: Over the window

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        if (Shell is not { Dragged: not null } shell || !e.DataTransfer.Contains(Marker)) return;
        _left = false;
        Follow(e.GetPosition(_layer));
        // The system only sends a drop where an effect is allowed. Link is the plain pointer, for a row that will say no.
        e.DragEffects = _over is null || shell.Offline ? DragDropEffects.None
            : _over.DataContext is SidebarPlaylist ? DragDropEffects.Copy : DragDropEffects.Link;
    }

    /// <summary>
    /// Out of the window no row is lit. Going from one control to the next is a leave too, with its enter in the same
    /// step: only a leave that stays one counts, or the ring would flicker and the offline toast repeat.
    /// </summary>
    private void OnDragLeave(object? sender, DragEventArgs e)
    {
        _left = true;
        Dispatcher.UIThread.Post(() =>
        {
            if (_left) Light(null);
        });
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        if (Shell is not { Dragged: { } dragged } shell || !e.DataTransfer.Contains(Marker)) return;
        Follow(e.GetPosition(_layer));
        if (_over is { } row) shell.DropOn(row.DataContext as SidebarPlaylist, dragged);
    }

    /// <summary>The chip goes along, and the row under the pointer lights.</summary>
    private void Follow(Point at)
    {
        _at = at;
        Canvas.SetLeft(_chip, at.X + 12);
        Canvas.SetTop(_chip, at.Y + 12);
        var button = Under()?.FindAncestorOfType<Button>(includeSelf: true);
        if (button == _railItem) Shell!.RailPlaylistsOpen = true;
        Light(button?.Classes.Contains("pl") == true ? button : null);
    }

    private Visual? Under() => _layer.TranslatePoint(_at, _window) is { } at ? _window.InputHitTest(at) as Visual : null;

    private void Light(Button? row)
    {
        if (row == _over) return;
        if (_over?.DataContext is SidebarPlaylist before) before.IsDropTarget = false;
        _over = row;
        if (row is null || Shell is not { } shell) return;
        if (shell.Offline) shell.ShowOfflinePlaylistChange();
        else if (row.DataContext is SidebarPlaylist playlist) playlist.IsDropTarget = true;
    }

    /// <summary>Near the top or bottom of the playlists they scroll (faster the nearer the edge), and another row comes under the pointer.</summary>
    private void ScrollNearEdge()
    {
        if (_over?.FindAncestorOfType<ScrollViewer>() is not { } list || _layer.TranslatePoint(_at, list) is not { Y: var y }) return;
        var h = list.Bounds.Height;
        var step = y < Edge ? -(Edge - y) / 4 : y > h - Edge ? (y - (h - Edge)) / 4 : 0;
        var to = Math.Clamp(list.Offset.Y + step, 0, Math.Max(0, list.Extent.Height - list.Viewport.Height));
        if (to == list.Offset.Y) return;
        list.Offset = new Vector(0, to);
        list.UpdateLayout();
        Follow(_at);
    }
}
