#if WINDOWS
using Avalonia.Threading;
using Windows.Media;
using Windows.Storage.Streams;

namespace Coral.Desktop.Playback;

/// <summary>
/// Windows' SystemMediaTransportControls for the main window: the media keys (with Coral in the background or
/// minimised), the volume flyout's media panel and the lock screen, with title, artist, album, artwork and timeline.
/// </summary>
public sealed class WindowsMediaSession : IMediaSession
{
    private readonly SystemMediaTransportControls _smtc;
    private double _length;

    public event Action<MediaCommand>? Command;

    public bool NeedsPosition => true;

    public WindowsMediaSession(IntPtr hwnd)
    {
        _smtc = SystemMediaTransportControlsInterop.GetForWindow(hwnd);
        _smtc.IsPlayEnabled = true;
        _smtc.IsPauseEnabled = true;
        _smtc.IsStopEnabled = true;
        _smtc.IsNextEnabled = true;
        _smtc.IsPreviousEnabled = true;
        _smtc.IsEnabled = false;
        _smtc.ButtonPressed += OnButton;
        _smtc.PlaybackPositionChangeRequested += OnSeek;
    }

    private void Raise(MediaCommand c) => Dispatcher.UIThread.Post(() => Command?.Invoke(c));

    private void OnButton(SystemMediaTransportControls sender, SystemMediaTransportControlsButtonPressedEventArgs e)
    {
        MediaCommandKind? kind = e.Button switch
        {
            SystemMediaTransportControlsButton.Play => MediaCommandKind.Play,
            SystemMediaTransportControlsButton.Pause => MediaCommandKind.Pause,
            SystemMediaTransportControlsButton.Stop => MediaCommandKind.Stop,
            SystemMediaTransportControlsButton.Next => MediaCommandKind.Next,
            SystemMediaTransportControlsButton.Previous => MediaCommandKind.Previous,
            _ => null,
        };
        if (kind is { } k) Raise(new MediaCommand(k));
    }

    private void OnSeek(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs e) =>
        Raise(new MediaCommand(MediaCommandKind.Seek, e.RequestedPlaybackPosition.TotalSeconds));

    public void SetTrack(NowPlayingInfo? track, byte[]? artwork)
    {
        var updater = _smtc.DisplayUpdater;
        if (track is null)
        {
            updater.ClearAll();
            updater.Update();
            _smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
            _smtc.IsEnabled = false;
            return;
        }
        _length = track.Duration;
        updater.Type = MediaPlaybackType.Music;
        updater.MusicProperties.Title = track.Title;
        updater.MusicProperties.Artist = track.Artist;
        updater.MusicProperties.AlbumTitle = track.Album;
        updater.MusicProperties.AlbumArtist = track.AlbumArtist ?? "";
        updater.MusicProperties.TrackNumber = (uint)Math.Max(track.TrackNumber, 0);
        updater.Thumbnail = artwork is { Length: > 0 } ? Stream(artwork) : null;
        updater.Update();
        _smtc.IsEnabled = true;
    }

    private static RandomAccessStreamReference Stream(byte[] bytes)
    {
        var stream = new InMemoryRandomAccessStream();
        using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
        {
            writer.WriteBytes(bytes);
            writer.StoreAsync().AsTask().GetAwaiter().GetResult();
            writer.FlushAsync().AsTask().GetAwaiter().GetResult();
            writer.DetachStream();
        }
        stream.Seek(0);
        return RandomAccessStreamReference.CreateFromStream(stream);
    }

    public void SetState(bool playing, double position, double duration, bool canNext)
    {
        _smtc.IsNextEnabled = canNext;
        if (duration > 0) _length = duration;
        _smtc.PlaybackStatus = playing ? MediaPlaybackStatus.Playing : MediaPlaybackStatus.Paused;
        var end = TimeSpan.FromSeconds(Math.Max(_length, 0));
        _smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            EndTime = end,
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = end,
            Position = TimeSpan.FromSeconds(Math.Clamp(position, 0, Math.Max(_length, 0))),
        });
    }

    public void Dispose()
    {
        _smtc.ButtonPressed -= OnButton;
        _smtc.PlaybackPositionChangeRequested -= OnSeek;
        _smtc.DisplayUpdater.ClearAll();
        _smtc.IsEnabled = false;
    }
}
#endif
