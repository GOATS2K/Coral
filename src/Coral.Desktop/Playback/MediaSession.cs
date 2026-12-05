using System.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.Playback;

/// <summary>What the OS's media controls show for the track (Windows' media flyout, macOS Now Playing).</summary>
public sealed record NowPlayingInfo(string Title, string Artist, string Album, double Duration);

public enum MediaCommandKind { Play, Pause, Toggle, Next, Previous, Stop, Seek }

/// <summary>A press of a system media control: a media key, the flyout, Control Center, headphones.</summary>
public sealed record MediaCommand(MediaCommandKind Kind, double Position = 0);

/// <summary>
/// The OS media session: SystemMediaTransportControls on Windows, MPRemoteCommandCenter and MPNowPlayingInfoCenter
/// on macOS. Implementations raise <see cref="Command"/> on the UI thread.
/// </summary>
public interface IMediaSession : IDisposable
{
    event Action<MediaCommand>? Command;

    /// <summary>The track shown, or null when nothing is loaded. <paramref name="artwork"/> is an encoded image.</summary>
    void SetTrack(NowPlayingInfo? track, byte[]? artwork);

    /// <summary>Playing or paused, with the playhead; the OS runs the clock on from here while playing.</summary>
    void SetState(bool playing, double position, double duration);
}

public sealed class NoMediaSession : IMediaSession
{
    public event Action<MediaCommand>? Command { add { } remove { } }
    public void SetTrack(NowPlayingInfo? track, byte[]? artwork) { }
    public void SetState(bool playing, double position, double duration) { }
    public void Dispose() { }
}

/// <summary>
/// Keeps an <see cref="IMediaSession"/> in step with the <see cref="Player"/>, and sends its buttons to the Player, so
/// the queue, Previous's 3 s restart and Play on (another device) behave as they do from the player bar.
/// </summary>
public sealed class MediaSessionBridge : IDisposable
{
    private readonly Player _player;
    private readonly IMediaSession _session;
    private readonly Func<SimpleTrackDto, Uri?> _art;
    private readonly Func<Uri, Task<byte[]>> _bytes;
    private Guid? _shown;
    private bool? _playing;

    /// <param name="art">The cover for a track, as the player bar shows it (queue entries mostly carry no artwork).</param>
    public MediaSessionBridge(Player player, IMediaSession session, Func<SimpleTrackDto, Uri?> art, Func<Uri, Task<byte[]>> bytes)
    {
        _player = player;
        _session = session;
        _art = art;
        _bytes = bytes;
        _session.Command += OnCommand;
        _player.PropertyChanged += OnPlayerChanged;
        _player.QueueChanged += OnQueueChanged;
        _player.Seeked += OnSeeked;
        Refresh();
    }

    private void OnCommand(MediaCommand c)
    {
        switch (c.Kind)
        {
            case MediaCommandKind.Play: _player.SetPaused(false); break;
            case MediaCommandKind.Pause:
            case MediaCommandKind.Stop: _player.SetPaused(true); break;
            case MediaCommandKind.Toggle: _player.Toggle(); break;
            case MediaCommandKind.Next: _player.Next(); break;
            case MediaCommandKind.Previous: _player.Previous(); break;
            case MediaCommandKind.Seek: _player.Seek(Math.Max(0, c.Position)); break;
        }
    }

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.Index): Refresh(); break;
            case nameof(Player.Paused) or nameof(Player.Starting) or nameof(Player.Duration): PushState(force: e.PropertyName == nameof(Player.Duration)); break;
        }
    }

    private void OnQueueChanged(object? sender, EventArgs e) => Refresh();

    private void OnSeeked(object? sender, EventArgs e) => PushState(force: true);

    private bool Playing => !_player.Paused && !_player.Starting;

    private void PushState(bool force)
    {
        if (_shown is null) return;
        var playing = Playing;
        if (!force && _playing == playing) return;
        _playing = playing;
        _session.SetState(playing, _player.Position, _player.Duration > 0 ? _player.Duration : _player.Current?.Track.DurationInSeconds ?? 0);
    }

    private void Refresh()
    {
        var current = _player.Current;
        if (current?.Id == _shown) return;
        _shown = current?.Id;
        _playing = null;
        if (current is null)
        {
            _session.SetTrack(null, null);
            return;
        }
        var t = current.Track;
        var info = new NowPlayingInfo(t.Title, t.ArtistLine(), t.Album.Name, t.DurationInSeconds);
        _session.SetTrack(info, null);
        PushState(force: true);
        _ = LoadArtwork(current, info);
    }

    private async Task LoadArtwork(QueueItem item, NowPlayingInfo info)
    {
        if (_art(item.Track) is not { } url) return;
        byte[] image;
        try
        {
            image = await _bytes(url);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            return;
        }
        if (_shown != item.Id) return;
        try
        {
            _session.SetTrack(info, image);
        }
        catch (Exception e)
        {
            // Fire-and-forget: log rather than lose it (the controls keep the track without a cover).
            Console.Error.WriteLine($"[Coral] system media controls artwork: {e.Message}");
            return;
        }
        PushState(force: true);
    }

    public void Dispose()
    {
        _session.Command -= OnCommand;
        _player.PropertyChanged -= OnPlayerChanged;
        _player.QueueChanged -= OnQueueChanged;
        _player.Seeked -= OnSeeked;
        _session.Dispose();
    }
}
