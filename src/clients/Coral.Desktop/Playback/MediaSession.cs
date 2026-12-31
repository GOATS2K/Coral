using System.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.Playback;

/// <summary>What the OS's media controls show for the track (Windows' media flyout, macOS Now Playing).</summary>
/// <param name="AlbumArtist">The album's artists ("Various Artists" for compilations); null until loaded.</param>
public sealed record NowPlayingInfo(string Title, string Artist, string Album, double Duration, string? AlbumArtist = null, int TrackNumber = 0);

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

    /// <summary>
    /// Playing or paused, with the playhead (the OS runs the clock on from here while playing), and whether Next has a
    /// track to go to.
    /// </summary>
    void SetState(bool playing, double position, double duration, bool canNext);

    /// <summary>
    /// The system keeps the last position it was told while the track plays on, so it is told again now and then.
    /// macOS and Linux count on by themselves.
    /// </summary>
    bool NeedsPosition => false;
}

public sealed class NoMediaSession : IMediaSession
{
    public event Action<MediaCommand>? Command { add { } remove { } }
    public void SetTrack(NowPlayingInfo? track, byte[]? artwork) { }
    public void SetState(bool playing, double position, double duration, bool canNext) { }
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
    private readonly Func<Guid, Task<string?>> _albumArtist;
    private readonly Dictionary<Guid, Task<string?>> _albumArtists = [];
    private Guid? _shown;
    private NowPlayingInfo? _info;
    private bool? _playing;
    private bool? _canNext;
    private double _told;

    /// <summary>How far the playhead moves before a system that needs it hears the position again.</summary>
    private const double TellEvery = 5;

    /// <param name="art">The cover for a track, as the player bar shows it (queue entries mostly carry no artwork).</param>
    /// <param name="albumArtist">An album's artist line (tracks don't carry it); asked once per album.</param>
    public MediaSessionBridge(Player player, IMediaSession session, Func<SimpleTrackDto, Uri?> art, Func<Uri, Task<byte[]>> bytes,
        Func<Guid, Task<string?>> albumArtist)
    {
        _player = player;
        _session = session;
        _art = art;
        _bytes = bytes;
        _albumArtist = albumArtist;
        _session.Command += OnCommand;
        _player.PropertyChanged += OnPlayerChanged;
        _player.QueueChanged += OnQueueChanged;
        _player.Seeked += OnSeeked;
        Refresh();
    }

    private void OnCommand(MediaCommand c)
    {
        Console.Error.WriteLine($"[Coral] system media controls: {c.Kind}");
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
            case nameof(Player.Paused) or nameof(Player.Starting) or nameof(Player.Repeat) or nameof(Player.HasNext): PushState(force: false); break;
            case nameof(Player.Duration): PushState(force: true); break;
            case nameof(Player.Position):
                // In a mix the last tune's start ends Next too, so a changed Next is told at once
                PushState(force: _session.NeedsPosition && Playing && Math.Abs(_player.Position - _told) >= TellEvery);
                break;
        }
    }

    private void OnQueueChanged(object? sender, EventArgs e)
    {
        Refresh();
        PushState(force: false);
    }

    private void OnSeeked(object? sender, EventArgs e) => PushState(force: true);

    private bool Playing => !_player.Paused && !_player.Starting;

    private void PushState(bool force)
    {
        if (_shown is null) return;
        var playing = Playing;
        var canNext = _player.HasNext;
        if (!force && _playing == playing && _canNext == canNext) return;
        _playing = playing;
        _canNext = canNext;
        _told = _player.Position;
        _session.SetState(playing, _player.Position, _player.Duration > 0 ? _player.Duration : _player.Current?.Track.DurationInSeconds ?? 0, canNext);
    }

    /// <summary>The playing album may have a new cover.</summary>
    public void ShowAgain()
    {
        _shown = null;
        Refresh();
    }

    private void Refresh()
    {
        var current = _player.Current;
        var info = current?.Track is { } t
            ? new NowPlayingInfo(t.Title, t.ArtistLine(), t.Album.Name, t.DurationInSeconds, TrackNumber: t.TrackNumber) : null;
        // The same entry is told again when its tags changed
        if (current?.Id == _shown && info == _info) return;
        (_shown, _info) = (current?.Id, info);
        _playing = null;
        if (current is null || info is null)
        {
            _session.SetTrack(null, null);
            return;
        }
        _session.SetTrack(info, null);
        PushState(force: true);
        // No system controls to show them in (Linux today): don't fetch the cover and album artist.
        if (_session is not NoMediaSession) LoadExtras(current, info).Forget();
    }

    /// <summary>The cover and the album artist, which need a request each; shown together once both are in.</summary>
    private async Task LoadExtras(QueueItem item, NowPlayingInfo info)
    {
        // Fire-and-forget: every failure is logged rather than lost; the controls keep what they already show.
        var image = Logged(() => Cover(item.Track), "artwork");
        var albumArtist = Logged(() => AlbumArtist(item.Track.Album.Id), "album artist");
        await Task.WhenAll(image, albumArtist);
        if (_shown != item.Id || _info != info || (image.Result is null && albumArtist.Result is null)) return;
        try
        {
            _session.SetTrack(info with { AlbumArtist = albumArtist.Result }, image.Result);
            PushState(force: true);
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls: {e.GetType().Name}: {e.Message}");
        }
    }

    /// <summary>The track's cover, or null when there's none: an album without artwork answers 404, which isn't a failure.</summary>
    private async Task<byte[]?> Cover(SimpleTrackDto track)
    {
        if (_art(track) is not { } url) return null;
        try
        {
            return await _bytes(url);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            // Not a failure: the album has no artwork.
            return null;
        }
    }

    private Task<string?> AlbumArtist(Guid album)
    {
        if (_albumArtists.TryGetValue(album, out var t) && !t.IsFaulted) return t;
        return _albumArtists[album] = _albumArtist(album);
    }

    private static async Task<T?> Logged<T>(Func<Task<T?>> load, string what) where T : class
    {
        try
        {
            return await load();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[Coral] system media controls {what}: {e.GetType().Name}: {e.Message}");
            return null;
        }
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
