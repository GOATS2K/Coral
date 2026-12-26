using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// Dragging tracks into other apps (Ableton Live, Explorer): they get the music files on this computer, as from Explorer.
/// From track rows (all picked ones, when the row is picked) and the player bar's track. Rows that change places by
/// dragging still do inside the window; their files go along once the pointer leaves it.
/// </summary>
public sealed class FileDrag
{
    private const double Threshold = 8;

    /// <summary>For tests: takes the files in place of the system's drag.</summary>
    internal static Action<IReadOnlyList<string>>? Override { get; set; }

    private readonly MainWindow _window;
    private Func<Task<IReadOnlyList<SimpleTrackDto>>>? _pressed;
    private bool _changesPlaces;
    private Point _start;
    /// <summary>The files are being looked up, and the button is still down.</summary>
    private bool _starting;

    public FileDrag(MainWindow window)
    {
        _window = window;
        window.AddHandler(InputElement.PointerPressedEvent, OnPress, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerMovedEvent, OnMove, RoutingStrategies.Tunnel, handledEventsToo: true);
        window.AddHandler(InputElement.PointerReleasedEvent, OnRelease, RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void OnPress(object? sender, PointerPressedEventArgs e)
    {
        _pressed = null;
        // Mouse or pen only: on touch a press and hold opens the row menu. With a key held the press picks rows.
        if (e.Pointer.Type == PointerType.Touch || e.KeyModifiers != KeyModifiers.None || !e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) return;
        if (_window.DataContext is not ShellViewModel { CanShowFiles: true } shell || e.Source is not Visual source) return;
        _pressed = TracksAt(shell, source);
        _changesPlaces = source.FindAncestorOfType<Button>(includeSelf: true)?.DataContext is TrackRowViewModel { PlaylistTrackId: not null }
                         || source.FindAncestorOfType<NowPlayingPanel>() is not null;
        _start = e.GetPosition(_window);
    }

    private static Func<Task<IReadOnlyList<SimpleTrackDto>>>? TracksAt(ShellViewModel shell, Visual source)
    {
        if (source.FindAncestorOfType<Button>(includeSelf: true) is { DataContext: TrackRowViewModel row } button && button.Classes.Contains("tr"))
        {
            // The Queue page's handle only changes places
            var handle = source.FindAncestorOfType<Border>(includeSelf: true)?.Classes.Contains("handle") == true;
            return handle || row.Gone || row.Track.Id == Guid.Empty ? null : () => shell.TracksToDrag(row);
        }
        var inBar = source.FindAncestorOfType<PlayerBar>() is not null
                    && source.GetSelfAndVisualAncestors().OfType<Control>().Any(c => c.Classes.Contains("menuSource"));
        return inBar && shell.Player.Current is { Track: var track } ? () => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([track]) : null;
    }

    private void OnMove(object? sender, PointerEventArgs e)
    {
        if (_starting) { e.Handled = true; return; }
        if (_pressed is not { } tracks || _window.DataContext is not ShellViewModel shell) return;
        if (!e.GetCurrentPoint(_window).Properties.IsLeftButtonPressed) { _pressed = null; return; }
        var at = e.GetPosition(_window);
        if (_changesPlaces
                ? new Rect(_window.ClientSize).Contains(at)
                : Math.Abs(at.X - _start.X) < Threshold && Math.Abs(at.Y - _start.Y) < Threshold) return;
        _pressed = null;
        _starting = true;
        e.Handled = true;
        e.Pointer.Capture(_window); // the row lets go: it doesn't play, and a list stops changing its order
        shell.Guarded(() => Drag(shell, tracks, e)).Forget();
    }

    private void OnRelease(object? sender, PointerReleasedEventArgs e)
    {
        _pressed = null;
        if (!_starting) return;
        _starting = false;
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    private async Task Drag(ShellViewModel shell, Func<Task<IReadOnlyList<SimpleTrackDto>>> load, PointerEventArgs e)
    {
        try
        {
            var tracks = await load();
            var files = await shell.FilesOf(tracks);
            // Let go before the files were there: a drag started now would drop them at once
            if (!_starting) return;
            if (files.Count == 0)
            {
                shell.ShowToast(new ToastViewModel(null, tracks.Count == 1 ? "Can’t find this file." : "Can’t find these files.", null));
                return;
            }
            if (Override is { } fake)
            {
                fake(files);
                return;
            }
            var data = new DataTransfer();
            foreach (var path in files)
            {
                if (await _window.StorageProvider.TryGetFileFromPathAsync(path) is { } file) data.Add(DataTransferItem.CreateFile(file));
            }
            if (!_starting) return;
            // Only ever a copy, so no app moves the music out of its folder
            await DragDrop.DoDragDropAsync(e, data, DragDropEffects.Copy);
        }
        finally
        {
            _starting = false;
            e.Pointer.Capture(null);
        }
    }
}
