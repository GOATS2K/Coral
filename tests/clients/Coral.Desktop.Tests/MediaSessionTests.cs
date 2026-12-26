using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Tests;

/// <summary>The OS media controls (SMTC, macOS Now Playing) show the Player's track and drive the Player.</summary>
[Collection(nameof(ConsoleError))]
public class MediaSessionTests
{
    private sealed record Shown(NowPlayingInfo? Track, byte[]? Art);
    private sealed record State(bool Playing, double Position, bool CanNext);

    private sealed class FakeSession : IMediaSession
    {
        public event Action<MediaCommand>? Command;
        public List<Shown> Tracks { get; } = [];
        public List<State> States { get; } = [];
        public bool NeedsPosition { get; set; }
        public void Press(MediaCommand c) => Command?.Invoke(c);
        public void SetTrack(NowPlayingInfo? track, byte[]? artwork) => Tracks.Add(new Shown(track, artwork));
        public void SetState(bool playing, double position, double duration, bool canNext) => States.Add(new State(playing, position, canNext));
        public void Dispose() { }
    }

    private readonly FakeEngine _engine = new();
    private readonly Player _player;
    private readonly FakeSession _session = new();
    private readonly TaskCompletionSource<byte[]> _art = new();
    private readonly TaskCompletionSource<string?> _albumArtist = new();

    public MediaSessionTests()
    {
        _player = new Player(_engine, () => Make.Api()) { Autoplay = false };
        _ = new MediaSessionBridge(_player, _session, t => t.Title == "A" ? new Uri("http://127.0.0.1/art.jpg") : null, _ => _art.Task,
            _ => _albumArtist.Task);
    }

    private void PlayTwo()
    {
        // Queue entries carry no artwork (as from shuffle, Play next, Play on): the cover comes from the track's album.
        _player.Play([new QueueItem(Make.Track("A", artist: "DJ Rashad"), null), new QueueItem(Make.Track("B"), null)]);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Idle(false));
        _player.Handle(new EngineEvent.Pause(false));
        _player.Handle(new EngineEvent.TimePos(1));
    }

    /// <summary>A mix alone in the queue: its tracklist comes after the sound, when the search ends while it plays.</summary>
    [Fact]
    public void Next_FollowsTheTunesOfAMix()
    {
        PlayTwo();
        _player.Play([new QueueItem(Make.Track("Night Ferry Mix", seconds: 3600), null)]);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Pause(false));
        _player.Handle(new EngineEvent.TimePos(1));
        Assert.False(_session.States[^1].CanNext);

        var t = _player.Current!.Track;
        MixTuneDto Tune(int start) => new() { Id = Guid.NewGuid(), Start = start, End = start + 600, Title = "Slow Harbour", Maybe = false, Over = false, ByUser = false, Matches = [] };
        _player.Mix = new MixDto
        {
            Track = new TrackDto
            {
                Id = t.Id, Title = t.Title, DurationInSeconds = 3600, TrackNumber = 1, DiscNumber = 1, SortIndex = 0, Artists = t.Artists, Genres = [], Favorited = false, Format = t.Format,
                Album = new SimpleAlbumDto { Id = t.Album.Id, Name = "Night Ferry", Artists = [], Type = AlbumType.Album, ReleaseYear = 2025, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false },
            },
            State = MixState.Ready, Revision = 1, Edited = false, Tunes = [Tune(0), Tune(600)],
        };
        Assert.True(_session.States[^1].CanNext);

        _player.Handle(new EngineEvent.TimePos(601)); // the last tune
        Assert.False(_session.States[^1].CanNext);
    }

    [Fact]
    public void TheTrackIsShownThenItsArtworkWhenItArrives()
    {
        PlayTwo();
        Assert.Equal(new NowPlayingInfo("A", "DJ Rashad", "Album", 200, TrackNumber: 1), _session.Tracks[^1].Track);
        Assert.Null(_session.Tracks[^1].Art);
        _art.SetResult([1, 2, 3]);
        Assert.Null(_session.Tracks[^1].Art); // shown with the album artist, together
        _albumArtist.SetResult("Various Artists");
        Assert.Equal([1, 2, 3], _session.Tracks[^1].Art);
        Assert.Equal("Various Artists", _session.Tracks[^1].Track?.AlbumArtist);
        Assert.True(_session.States[^1].Playing);
    }

    [Fact]
    public void NewTagsOfThePlayingTrackAreShown()
    {
        PlayTwo();
        var told = _session.Tracks.Count;
        _player.ShowNew([_player.Current!.Track]);
        Assert.Equal(told, _session.Tracks.Count);

        _player.ShowNew([_player.Current!.Track with { Title = "A (VIP)" }]);

        Assert.Equal("A (VIP)", _session.Tracks[^1].Track?.Title);
        Assert.True(_session.States[^1].Playing);
    }

    /// <summary>With no system controls, the cover and album artist aren't fetched for each track.</summary>
    [Fact]
    public void WithoutSystemControlsNothingIsFetched()
    {
        var fetched = 0;
        var player = new Player(new FakeEngine(), () => Make.Api()) { Autoplay = false };
        _ = new MediaSessionBridge(player, new NoMediaSession(), _ => new Uri("http://127.0.0.1/art.jpg"),
            _ => { fetched++; return Task.FromResult<byte[]>([1]); }, _ => { fetched++; return Task.FromResult<string?>("X"); });
        player.Play([new QueueItem(Make.Track("A"), null)]);
        Assert.Equal(0, fetched);
    }

    /// <summary>An album without artwork answers 404: no cover, nothing logged, and the album artist still shows.</summary>
    [Fact]
    public void AMissingCoverIsNoCoverNotAnError()
    {
        var session = new FakeSession();
        var player = new Player(new FakeEngine(), () => Make.Api()) { Autoplay = false };
        _ = new MediaSessionBridge(player, session, _ => new Uri("http://127.0.0.1/art.jpg"),
            _ => Task.FromException<byte[]>(new HttpRequestException("Not found", null, System.Net.HttpStatusCode.NotFound)),
            _ => Task.FromResult<string?>("Various Artists"));
        var log = new StringWriter();
        var stderr = Console.Error;
        Console.SetError(log);
        try
        {
            player.Play([new QueueItem(Make.Track("A"), null)]);
        }
        finally
        {
            Console.SetError(stderr);
        }
        Assert.Equal("Various Artists", session.Tracks[^1].Track?.AlbumArtist);
        Assert.Null(session.Tracks[^1].Art);
        Assert.DoesNotContain("artwork", log.ToString());
    }

    [Fact]
    public void PausingAndSeekingUpdateTheState()
    {
        PlayTwo();
        _player.Handle(new EngineEvent.Pause(true));
        Assert.False(_session.States[^1].Playing);
        _player.Seek(42);
        Assert.Equal(42, _session.States[^1].Position);
    }

    /// <summary>Windows keeps the last position it was told: 20 s into a track it still said 0:00.</summary>
    [Fact]
    public void OneMoreTimeForASystemThatNeedsThePosition()
    {
        _session.NeedsPosition = true;
        PlayTwo();
        _session.States.Clear();
        for (var second = 1.0; second <= 20; second += 0.5) _player.Handle(new EngineEvent.TimePos(second));
        // It heard 1 s when the track started.
        Assert.Equal([6, 11, 16], _session.States.Select(s => s.Position));
        Assert.All(_session.States, s => Assert.True(s.Playing));

        _player.Handle(new EngineEvent.Pause(true));
        _session.States.Clear();
        _player.Handle(new EngineEvent.TimePos(30));
        Assert.Empty(_session.States);
    }

    [Fact]
    public void ASystemThatCountsOnHearsNothingMoreWhileItPlays()
    {
        PlayTwo();
        _session.States.Clear();
        for (var second = 1; second <= 20; second++) _player.Handle(new EngineEvent.TimePos(second));
        Assert.Empty(_session.States);
    }

    [Fact]
    public void NextIsOnlyEnabledWhenThereIsANextTrack()
    {
        PlayTwo();
        Assert.True(_session.States[^1].CanNext);
        _player.Next();
        Assert.False(_session.States[^1].CanNext);
        _player.CycleRepeat(); // All: Next wraps to the first track
        Assert.True(_session.States[^1].CanNext);
    }

    [Fact]
    public void ButtonsDriveThePlayer()
    {
        PlayTwo();
        _engine.Calls.Clear();
        _session.Press(new MediaCommand(MediaCommandKind.Pause));
        Assert.Equal(["pause"], _engine.Calls);
        _session.Press(new MediaCommand(MediaCommandKind.Next));
        Assert.Equal("B", _player.Current?.Track.Title);
        Assert.Equal("B", _session.Tracks[^1].Track?.Title);
        _session.Press(new MediaCommand(MediaCommandKind.Previous));
        Assert.Equal("A", _player.Current?.Track.Title);
    }
}

/// <summary>macOS only: the real MPNowPlayingInfoCenter and MPRemoteCommandCenter, through MacMediaSession's interop.</summary>
[Collection(nameof(Snapshots))]
public class MacMediaSessionTests
{
    private static readonly byte[] Png = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAgAAAAICAIAAABLbSncAAAAFElEQVR4nGM8EWDDgA0wYRUdtBIADpsBZHzd7RcAAAAASUVORK5CYII=");

    [Avalonia.Headless.XUnit.AvaloniaFact]
    public void NowPlayingHoldsTheTrackAndCommandsComeBack()
    {
        if (!OperatingSystem.IsMacOS()) return;
        using var session = new MacMediaSession();
        var got = new List<MediaCommand>();
        session.Command += got.Add;

        session.SetTrack(new NowPlayingInfo("Feelin", "DJ Rashad", "Double Cup", 271), Png);
        session.SetTrack(new NowPlayingInfo("Feelin", "DJ Rashad", "Double Cup", 271, "DJ Rashad", 1), Png);
        session.SetState(playing: true, position: 12, duration: 271, canNext: false);
        Assert.Equal(new MacMediaSession.ShownInfo("Feelin", true, 1, "DJ Rashad", false), session.Shown());
        session.SetState(playing: false, position: 13, duration: 271, canNext: true);
        Assert.True(session.Shown().NextEnabled);
        Assert.Equal(2, session.Shown().State);

        Assert.Equal(0, session.Press(MediaCommandKind.Toggle));
        Assert.Equal(0, session.Press(MediaCommandKind.Next));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        Assert.Equal([MediaCommandKind.Toggle, MediaCommandKind.Next], got.Select(c => c.Kind));

        session.SetTrack(null, null);
        Assert.Null(session.Shown().Title);
    }
}
