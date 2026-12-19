using System.Diagnostics;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>
/// The plays this computer logs (POST api/history/plays with an id) and the listened seconds it reports
/// (PUT api/history/plays/{id}), fed through the engine's events as mpv sends them.
/// </summary>
public class PlayReportTests
{
    private readonly FakeEngine _engine = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly Player _player;

    public PlayReportTests()
    {
        _player = new Player(_engine, () => _api) { Autoplay = false };
    }

    private sealed record Logged(Guid TrackId, Guid PlayId);
    private sealed record Put(Guid PlayId, int Seconds);

    private List<Logged> Logs => _api.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ICoralApi.LogPlay))
        .Select(c => new Logged((Guid)c.GetArguments()[0]!, (Guid)c.GetArguments()[2]!)).ToList();

    private List<Put> Puts => _api.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(ICoralApi.UpdatePlay))
        .Select(c => new Put((Guid)c.GetArguments()[0]!, (int)c.GetArguments()[1]!)).ToList();

    /// <summary>Plays the tracks from <paramref name="start"/> and lets the file load, as mpv does.</summary>
    private void Play(IReadOnlyList<SimpleTrackDto> tracks, int start = 0)
    {
        _player.Play(tracks, _ => null, start);
        _player.Handle(new EngineEvent.FileLoaded());
    }

    /// <summary>mpv's time-pos while playing, every 0.25 s from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private void Hear(double from, double to)
    {
        for (var at = from; at <= to + 1e-9; at += 0.25) _player.Handle(new EngineEvent.TimePos(at));
    }

    private void Pause() => _player.Handle(new EngineEvent.Pause(true));

    private Guid Play0 => Logs[0].PlayId;

    [Fact]
    public void AStartLogsThePlayWithANewId()
    {
        var track = Make.Track("One");
        Play([track]);

        var log = Assert.Single(Logs);
        Assert.Equal(track.Id, log.TrackId);
        Assert.NotEqual(Guid.Empty, log.PlayId);
        Assert.Equal(log.PlayId, _player.PlayId);
    }

    [Fact]
    public void PauseReportsTheSecondsHeard()
    {
        Play([Make.Track("One")]);
        Hear(0, 10);
        Pause();

        Assert.Equal([new Put(Play0, 10)], Puts);
    }

    [Fact]
    public void PausesAddNothing()
    {
        Play([Make.Track("One")]);
        Hear(0, 5);
        Pause();
        Pause(); // paused for a while: no reports, the same value isn't sent again
        _player.Handle(new EngineEvent.Pause(false));
        Hear(5, 10);
        Pause();

        Assert.Equal([new Put(Play0, 5), new Put(Play0, 10)], Puts);
    }

    [Fact]
    public void ASeekForwardAddsNothing()
    {
        Play([Make.Track("One")]);
        Hear(0, 5);
        _player.Seek(100);
        _player.Handle(new EngineEvent.TimePos(5.1)); // a late report from before the seek
        Hear(100, 105);
        Pause();

        Assert.Equal([new Put(Play0, 10)], Puts);
    }

    [Fact]
    public void ASeekBackAddsNothing()
    {
        Play([Make.Track("One")]);
        Hear(0, 20);
        _player.Seek(2);
        Hear(2, 7);
        Pause();

        Assert.Equal([new Put(Play0, 25)], Puts);
    }

    [Fact]
    public void ASmallSeekForwardAddsNothing()
    {
        Play([Make.Track("One")]);
        Hear(0, 5);
        _player.Seek(5.75);
        Hear(5.75, 6.75);
        Pause();

        Assert.Equal([new Put(Play0, 6)], Puts);
    }

    [Fact]
    public void ASkipAfterThreeSecondsReportsThreeAndLogsTheNextTrack()
    {
        var tracks = new[] { Make.Track("One"), Make.Track("Two") };
        Play(tracks);
        Hear(0, 3);

        _player.Next();

        Assert.Equal([new Put(Play0, 3)], Puts);
        Assert.Equal([tracks[0].Id, tracks[1].Id], Logs.Select(l => l.TrackId));
        Assert.NotEqual(Logs[0].PlayId, Logs[1].PlayId);
        Assert.Equal(Logs[1].PlayId, _player.PlayId);
    }

    [Fact]
    public void ThePlayIsReportedOnceAsItReachesTheThreshold()
    {
        Play([Make.Track("One", seconds: 200)]);
        Hear(0, 99.75);
        Assert.Empty(Puts);

        Hear(100, 100);
        Assert.Equal([new Put(Play0, 100)], Puts);

        Hear(100.25, 110);
        Assert.Single(Puts);
        Pause();
        Assert.Equal([new Put(Play0, 100), new Put(Play0, 110)], Puts);
    }

    [Theory]
    [InlineData(200, 100)]
    [InlineData(201, 101)]
    [InlineData(480, 240)]
    [InlineData(600, 240)]
    [InlineData(0, 0)]
    public void TheThresholdIsHalfTheTrackAtMostFourMinutes(int duration, int threshold) =>
        Assert.Equal(threshold, PlayReporter.Threshold(duration));

    [Fact]
    public void RepeatOneMakesEveryLoopANewPlay()
    {
        var track = Make.Track("One", seconds: 10);
        Play([track]);
        _player.Repeat = RepeatMode.One;
        Hear(0, 9.75);

        Hear(0, 4); // mpv looped the file

        Assert.Equal(2, Logs.Count);
        Assert.All(Logs, l => Assert.Equal(track.Id, l.TrackId));
        Assert.NotEqual(Logs[0].PlayId, Logs[1].PlayId);
        // The first loop reached the threshold (5 s) and then ended at 9.
        Assert.Equal([new Put(Logs[0].PlayId, 5), new Put(Logs[0].PlayId, 9)], Puts);
        Pause();
        Assert.Equal(new Put(Logs[1].PlayId, 4), Puts[^1]);
    }

    [Fact]
    public void RepeatOneAndASeekToTheStartIsTheSamePlay()
    {
        Play([Make.Track("One", seconds: 10)]);
        _player.Repeat = RepeatMode.One;
        Hear(0, 9.5);

        _player.Seek(0);
        _player.Handle(new EngineEvent.TimePos(9.6)); // late, from before the seek
        Hear(0, 2);

        Assert.Single(Logs);
        Pause();
        Assert.Equal(new Put(Play0, 11), Puts[^1]);
    }

    [Fact]
    public void WithoutRepeatOneTheStartAgainIsTheSamePlay()
    {
        Play([Make.Track("One", seconds: 10)]);
        Hear(0, 9.75);
        Hear(0, 1);

        Assert.Single(Logs);
    }

    [Fact]
    public void TheSameTrackTwiceGetsTwoPlays()
    {
        var track = Make.Track("One");
        Play([track, track]);
        Hear(0, 2);

        _player.Handle(new EngineEvent.PlaylistPos(1)); // the gapless change

        Assert.Equal([track.Id, track.Id], Logs.Select(l => l.TrackId));
        Assert.NotEqual(Logs[0].PlayId, Logs[1].PlayId);
        Assert.Equal([new Put(Logs[0].PlayId, 2)], Puts);
    }

    [Fact]
    public void PreviousToALeftTrackIsANewPlay()
    {
        var tracks = new[] { Make.Track("One"), Make.Track("Two") };
        Play(tracks);
        Hear(0, 1);
        _player.Next();
        _player.Handle(new EngineEvent.FileLoaded());
        Hear(0, 2);

        _player.Previous();

        Assert.Equal([tracks[0].Id, tracks[1].Id, tracks[0].Id], Logs.Select(l => l.TrackId));
        Assert.Equal(3, Logs.Select(l => l.PlayId).Distinct().Count());
        Assert.Equal([new Put(Logs[0].PlayId, 1), new Put(Logs[1].PlayId, 2)], Puts);
    }

    [Fact]
    public void PlayingAgainAfterTheEndOfTheQueueIsANewPlay()
    {
        Play([Make.Track("One", seconds: 10)]);
        Hear(0, 9.75);
        _player.Handle(new EngineEvent.Idle(true));

        Assert.Null(_player.PlayId);
        Assert.Equal(new Put(Play0, 9), Puts[^1]);

        _player.Toggle();
        Assert.Equal(2, Logs.Count);
        Assert.NotEqual(Logs[0].PlayId, Logs[1].PlayId);
    }

    [Fact]
    public void AnotherDeviceTakingOverReportsWhatPlayedHere()
    {
        Play([Make.Track("One")]);
        Hear(0, 7);

        // RemoteControl.EnterRemote
        _player.Remote = _ => { };
        _player.Halt();

        Assert.Equal([new Put(Play0, 7)], Puts);
        Assert.Null(_player.PlayId);
    }

    [Fact]
    public void MirroringAnotherDeviceReportsNothing()
    {
        _player.Remote = _ => { };
        var track = Make.Track("One");
        _player.Mirror(new PlayerState([new QueueItem(track, null)], 0, true, 0, false, null, RepeatMode.Off, false, null, null));
        Hear(0, 10);
        _player.Handle(new EngineEvent.Pause(true));
        _player.Handle(new EngineEvent.PlaylistPos(1));

        Assert.Empty(Logs);
        Assert.Empty(Puts);
    }

    [Fact]
    public void CarryingOnPartWayLogsNoPlay()
    {
        var track = Make.Track("One");
        _player.Resume(new PlayerState([new QueueItem(track, null)], 0, true, 50, false, null, RepeatMode.Off, false, null, null));
        _player.Handle(new EngineEvent.FileLoaded());
        Hear(50, 60);
        Pause();

        Assert.Empty(Logs);
        Assert.Empty(Puts);
    }

    [Fact]
    public void AFailedLogKeepsPlayingAndSendsNoReports()
    {
        _api.LogPlay(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "Track not found." }, System.Net.HttpStatusCode.NotFound));
        var tracks = new[] { Make.Track("One"), Make.Track("Two") };
        Play(tracks);
        Hear(0, 5);
        Pause();

        Assert.Empty(Puts);
        Assert.Equal(0, _player.Index);
        Assert.Null(_player.Error);
        Assert.Contains($"append /stream/{tracks[1].Id}", _engine.Calls);
    }

    [Fact]
    public void AFailedReportKeepsPlaying()
    {
        _api.UpdatePlay(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "unreachable" }));
        var tracks = new[] { Make.Track("One"), Make.Track("Two") };
        Play(tracks);
        Hear(0, 5);
        Pause();
        _player.Handle(new EngineEvent.Pause(false));
        Hear(5, 8);

        _player.Next();

        Assert.Equal([new Put(Play0, 5), new Put(Play0, 8)], Puts);
        Assert.Equal(1, _player.Index);
        Assert.Null(_player.Error);
    }

    [Fact]
    public async Task AReportWaitsForItsLog()
    {
        var logged = new TaskCompletionSource();
        _api.LogPlay(Arg.Any<Guid>(), Arg.Any<Guid?>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).Returns(logged.Task);
        Play([Make.Track("One")]);
        Hear(0, 3);
        Pause();
        Assert.Empty(Puts);

        logged.SetResult();

        // The report's continuation may be posted: wait for it.
        for (var n = 0; n < 200 && Puts.Count == 0; n++) await Task.Delay(10);
        Assert.Equal([new Put(Play0, 3)], Puts);
    }

    [Fact]
    public void QuittingWaitsAtMostTheGivenTime()
    {
        _api.UpdatePlay(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new TaskCompletionSource().Task);
        Play([Make.Track("One")]);
        Hear(0, 3);

        var clock = Stopwatch.StartNew();
        _player.EndPlayNow(TimeSpan.FromMilliseconds(300));

        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), $"took {clock.Elapsed}");
        Assert.Equal([new Put(Play0, 3)], Puts);
        Assert.Null(_player.PlayId);
    }

    [Fact]
    public async Task SignOutReportsThePlay()
    {
        Play([Make.Track("One")]);
        Hear(0, 4);

        await _player.EndPlay();

        Assert.Equal([new Put(Play0, 4)], Puts);
    }
}

public class ListenedTimeTests
{
    [Fact]
    public void SmallForwardStepsAdd()
    {
        var t = new ListenedTime(0);
        foreach (var at in new[] { 0.3, 0.9, 1.5, 2.4 }) t.Heard(at);
        Assert.Equal(2, t.Seconds);
    }

    [Fact]
    public void JumpsAndStepsBackAddNothing()
    {
        var t = new ListenedTime(0);
        t.Heard(0.5);
        t.Heard(30); // a seek
        t.Heard(30.5);
        t.Heard(1); // back
        t.Heard(1.5);
        Assert.Equal(1, t.Seconds);
        Assert.True(t.Flowing);
    }

    [Fact]
    public void AfterJumpedTheNextReportIsAStart()
    {
        var t = new ListenedTime(0);
        t.Heard(0.5);
        t.Jumped();
        t.Heard(0.75);
        Assert.False(t.Flowing);
        t.Heard(1.25);
        Assert.Equal(1, t.Seconds); // 0.5 before the jump, 0.5 after it
        Assert.True(t.Flowing);
    }
}
