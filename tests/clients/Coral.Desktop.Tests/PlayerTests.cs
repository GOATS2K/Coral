using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using NSubstitute;

namespace Coral.Desktop.Tests;

public class PlayerTests
{
    private readonly FakeEngine _engine = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly Player _player;
    private readonly List<SimpleTrackDto> _tracks = [Make.Track("One"), Make.Track("Two"), Make.Track("Three")];

    public PlayerTests()
    {
        _player = new Player(_engine, () => _api) { Autoplay = false };
    }

    private string Path(int i) => $"/stream/{_tracks[i].Id}";

    [Fact]
    public void Play_LoadsTheTrackAndQueuesTheNextForGaplessPlayback()
    {
        _player.Play(_tracks, _ => null, start: 1);

        Assert.Equal(1, _player.Index);
        Assert.Equal("Two", _player.Current!.Track.Title);
        Assert.Equal([$"replace {Path(1)}", "play", $"append {Path(2)}"], _engine.Calls.Where(c => !c.StartsWith("volume")));
    }

    [Fact]
    public void AFailedStreamRequestLeavesThePlayerPausedAndStopped()
    {
        _player.Play(_tracks, _ => null);
        Assert.False(_player.Paused);
        _api.Stream(_tracks[1].Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromException<StreamDto>(new CoralApiException(new ApiError { Error = "Transcoding failed" }, System.Net.HttpStatusCode.InternalServerError)));
        _engine.Calls.Clear();

        _player.Next();

        Assert.Equal("Transcoding failed", _player.Error);
        Assert.True(_player.Paused);
        Assert.Contains("stop", _engine.Calls);
    }

    [Fact]
    public void Play_RebasesStreamLinksOntoTheConfiguredServer()
    {
        _player.Play(_tracks, _ => null);

        Assert.Equal("203.0.113.5", _engine.Playlist[0].Host);
        Assert.Equal(5036, _engine.Playlist[0].Port);
    }

    [Fact]
    public void EngineMovingToTheAppendedEntry_AdvancesTheQueueAndAppendsTheNext()
    {
        _player.Play(_tracks, _ => null);
        _engine.Calls.Clear();

        _player.Handle(new EngineEvent.PlaylistPos(1));

        Assert.Equal(1, _player.Index);
        Assert.Equal(["remove 0", $"append {Path(2)}"], _engine.Calls);
        _api.Received().LogPlay(Arg.Is<LogPlayRequest>(r => r.TrackId == _tracks[1].Id && r.PlaylistId == null && r.Id != null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Next_AtTheEndWithoutRepeat_DoesNothing()
    {
        _player.Play(_tracks, _ => null, start: 2);
        _engine.Calls.Clear();

        _player.Next();

        Assert.Equal(2, _player.Index);
        Assert.Empty(_engine.Calls);
    }

    [Fact]
    public void Next_AtTheEndWithRepeatAll_WrapsToTheFirstTrack()
    {
        _player.Repeat = RepeatMode.All;
        _player.Play(_tracks, _ => null, start: 2);

        _player.Next();

        Assert.Equal(0, _player.Index);
    }

    [Fact]
    public void Previous_PastThreeSeconds_RestartsTheTrack()
    {
        _player.Play(_tracks, _ => null, start: 1);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(42));
        _engine.Calls.Clear();

        _player.Previous();

        Assert.Equal(1, _player.Index);
        Assert.Equal(["seek 0"], _engine.Calls);
    }

    [Fact]
    public void Starting_HoldsUntilThePlayheadMoves()
    {
        _player.Play(_tracks, _ => null, start: 1);
        Assert.True(_player.Starting);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(0));
        Assert.True(_player.Starting); // loaded, but no audio yet
        _player.Handle(new EngineEvent.TimePos(0.12));
        Assert.False(_player.Starting);
        Assert.Equal(0.12, _player.Position);

        _player.Seek(60);
        Assert.True(_player.Starting);
        _player.Handle(new EngineEvent.TimePos(60.1));
        Assert.False(_player.Starting);
    }

    [Fact]
    public void ASeekBeforeTheFileHasLoaded_StartsItThere()
    {
        // Play on: the app in control sends PlayTracks and Seek at once
        var link = new TaskCompletionSource<StreamDto>();
        var stream = _api.Stream(_tracks[0].Id, "", "").Result;
        _api.Stream(_tracks[0].Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(link.Task);
        _player.Play(_tracks, _ => null);
        _player.Seek(300);
        Assert.DoesNotContain("seek 300", _engine.Calls); // the engine may still have the track before
        link.SetResult(stream);
        Assert.Contains($"replace {Path(0)}", _engine.Calls);
        _engine.Calls.Clear();
        _player.Handle(new EngineEvent.FileLoaded());
        Assert.Equal(["seek 300", "play"], _engine.Calls);
        Assert.Equal(300, _player.Position);
    }

    [Fact]
    public void Previous_InTheFirstSeconds_GoesBackATrack()
    {
        _player.Play(_tracks, _ => null, start: 1);

        _player.Previous();

        Assert.Equal(0, _player.Index);
    }

    [Fact]
    public void Previous_IgnoresALatePositionFromTheTrackBefore()
    {
        _player.Play(_tracks, _ => null, start: 0);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(150));
        _player.Next();
        _player.Handle(new EngineEvent.TimePos(151)); // the old track's, arriving after the change

        _player.Previous();

        Assert.Equal(0, _player.Index);
    }

    [Fact]
    public void Remove_CannotRemoveThePlayingTrack()
    {
        _player.Play(_tracks, _ => null);

        _player.Remove(_player.Queue[0].Id);
        _player.Remove(_player.Queue[2].Id);

        Assert.Equal(["One", "Two"], _player.Queue.Select(q => q.Track.Title));
    }

    [Fact]
    public void Move_ReordersAndRefreshesTheGaplessNext()
    {
        _player.Play(_tracks, _ => null);
        _engine.Calls.Clear();

        _player.Move(2, 1);

        Assert.Equal(["One", "Three", "Two"], _player.Queue.Select(q => q.Track.Title));
        Assert.Contains($"append {Path(2)}", _engine.Calls);
    }

    [Fact]
    public void PlayNext_InsertsAfterThePlayingTrack()
    {
        _player.Play(_tracks, _ => null);
        var extra = Make.Track("Extra");

        _player.PlayNext(extra, null);

        Assert.Equal(["One", "Extra", "Two", "Three"], _player.Queue.Select(q => q.Track.Title));
    }

    [Fact]
    public void ClearQueue_KeepsOnlyThePlayingTrack()
    {
        _player.Play(_tracks, _ => null, start: 1);

        _player.ClearQueue();

        Assert.Equal(["Two"], _player.Queue.Select(q => q.Track.Title));
        Assert.Equal(0, _player.Index);
    }

    [Fact]
    public void ShufflePlay_KeepsEveryTrackOnce()
    {
        _player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null)).ToList());

        Assert.True(_player.Shuffle);
        Assert.Equal(0, _player.Index);
        Assert.Equal(_tracks.Select(t => t.Id).Order(), _player.Queue.Select(q => q.Track.Id).Order());
    }

    [Fact]
    public void FailedTrack_PausesAndReportsAnError()
    {
        _player.Play(_tracks, _ => null);

        _player.Handle(new EngineEvent.EndFile("loading failed"));

        Assert.True(_player.Paused);
        Assert.NotNull(_player.Error);
        Assert.Contains("stop", _engine.Calls);
    }

    [Fact]
    public void FailedTrack_ThatWasReplaced_IsNotAnErrorForTheNewOne()
    {
        _player.Play(_tracks, _ => null);
        _engine.Replaced.Add(1); // the user picked another track before the old one's error was read

        _player.Handle(new EngineEvent.EndFile("loading failed", Entry: 1));

        Assert.Null(_player.Error);
        Assert.DoesNotContain("stop", _engine.Calls);
    }

    [Fact]
    public void Idle_AfterTheLastTrack_StopsAtTheStart()
    {
        _player.Play(_tracks, _ => null, start: 2);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(150));

        _player.Handle(new EngineEvent.Idle(true));

        Assert.True(_player.Paused);
        Assert.Equal(0, _player.Position);
    }

    [Fact]
    public void Toggle_AfterIdle_ReloadsTheTrack()
    {
        _player.Play(_tracks, _ => null, start: 2);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Idle(true));
        _engine.Calls.Clear();

        _player.Toggle();

        Assert.Equal($"replace {Path(2)}", _engine.Calls[0]);
    }

    [Fact]
    public void CycleRepeat_GoesOffAllOneOff()
    {
        Assert.Equal(RepeatMode.Off, _player.Repeat);
        _player.CycleRepeat();
        Assert.Equal(RepeatMode.All, _player.Repeat);
        _player.CycleRepeat();
        Assert.Equal(RepeatMode.One, _player.Repeat);
        _player.CycleRepeat();
        Assert.Equal(RepeatMode.Off, _player.Repeat);
    }

    [Theory]
    [InlineData("http://localhost:5000/hls/a/b.m3u8?x=1", "http://127.0.0.1:5036/hls/a/b.m3u8?x=1")]
    [InlineData("/api/stream/file/abc", "http://127.0.0.1:5036/api/stream/file/abc")]
    public void Rebase_KeepsPathAndQuery(string link, string expected)
    {
        Assert.Equal(expected, Player.Rebase(new Uri("http://127.0.0.1:5036/"), link)!.ToString());
    }
}
