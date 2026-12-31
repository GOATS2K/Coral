using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Coral.Desktop.Tests;

public class PlayerTests
{
    private readonly FakeEngine _engine = new();
    private readonly ICoralApi _api = Make.Api();
    private readonly FakeTimeProvider _time = new();
    private readonly Player _player;
    private readonly List<SimpleTrackDto> _tracks = [Make.Track("One"), Make.Track("Two"), Make.Track("Three")];

    public PlayerTests()
    {
        _player = new Player(_engine, () => _api, _time) { Autoplay = false };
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
        _api.Stream(_tracks[1].Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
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
        _api.Stream(_tracks[0].Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(link.Task);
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

    private readonly Guid _playlist = Guid.NewGuid();

    private List<PlaylistTrackDto> Entries() =>
        _tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList();

    private QueueOrder? Follow(List<PlaylistTrackDto> entries, params int[] order) =>
        _player.FollowPlaylist(_playlist, entries, order.Select(i => entries[i]).ToList());

    [Fact]
    public void FollowPlaylist_GivesTheEngineOnlyANewNextTrack()
    {
        var entries = Entries();
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(90));
        _engine.Calls.Clear();

        Follow(entries, 0, 2, 1);

        Assert.Equal(["clear-upcoming", $"append {Path(2)}"], _engine.Calls);
        Assert.Equal(90, _player.Position);
        _player.Handle(new EngineEvent.PlaylistPos(1));
        Assert.Equal("Three", _player.Current?.Track.Title);
    }

    [Fact]
    public void FollowPlaylist_WithTheSameOrderLeavesTheEngineAlone()
    {
        var entries = Entries();
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());
        _engine.Calls.Clear();

        Assert.True(_player.PutBack(Follow(entries, 0, 1, 2)!));

        Assert.Empty(_engine.Calls);
    }

    [Fact]
    public void FollowPlaylist_RepeatAllGoesOnWithTheNewFirstTrack()
    {
        var entries = Entries();
        _player.Repeat = RepeatMode.All;
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());

        Follow(entries, 1, 2, 0);

        Assert.Equal($"append {Path(1)}", _engine.Calls[^1]);
    }

    [Fact]
    public void FollowPlaylist_LinesAutoplayUpAgainAfterTheLastTrack()
    {
        var entries = Entries();
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());
        var similar = Make.Track("Similar");
        _api.RecommendationsForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([similar]));
        _player.Autoplay = true;

        Follow(entries, 1, 2, 0);
        Assert.Equal(["Two", "Three", "One", "Similar"], _player.Queue.Select(q => q.Track.Title));
        Follow(entries, 0, 1, 2);
        Assert.Equal(["One", "Two", "Three"], _player.Queue.Select(q => q.Track.Title));
        Assert.Equal($"append {Path(1)}", _engine.Calls[^1]);
    }

    [Fact]
    public void FollowPlaylist_LeavesAnotherDevicesQueueAlone()
    {
        var entries = Entries();
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());
        var sent = 0;
        _player.Remote = _ => sent++;

        Assert.Null(Follow(entries, 0, 2, 1));

        Assert.Equal(["One", "Two", "Three"], _player.Queue.Select(q => q.Track.Title));
        Assert.Equal(0, sent);
    }

    [Fact]
    public void FollowPlaylist_FollowsAQueueFromAnotherDevice()
    {
        _tracks.Add(_tracks[1]); // One, Two, Three, Two
        var entries = Entries();
        _player.Play(entries.Select(e => new QueueItem(e.Track, null, Playlist: _playlist)).ToList());

        Follow(entries, 0, 3, 1, 2);
        _player.FollowPlaylist(_playlist, [entries[0], entries[3], entries[1], entries[2]], [entries[3], entries[0], entries[1], entries[2]]);

        Assert.Equal([entries[3].Id, entries[0].Id, entries[1].Id, entries[2].Id], _player.Queue.Select(q => q.PlaylistEntry!.Value));
        Assert.Equal("One", _player.Current?.Track.Title);
    }

    [Fact]
    public async Task AMoveBeforeTheStreamLinkCameStillGetsTheNextTrack()
    {
        var link = new TaskCompletionSource<StreamDto>();
        var ready = await _api.Stream(_tracks[0].Id, "original", "original");
        _api.Stream(_tracks[0].Id, Arg.Any<string>(), Arg.Any<string>()).Returns(link.Task);
        var entries = Entries();
        _player.Play(entries.Select(e => QueueItem.Of(e, _playlist)).ToList());

        Follow(entries, 1, 0, 2);
        link.SetResult(ready);
        for (var i = 0; i < 100 && _engine.Playlist.Count < 2; i++) await Task.Delay(10);

        Assert.Equal([Path(0), Path(2)], _engine.Playlist.Select(u => u.AbsolutePath));
        _player.Handle(new EngineEvent.PlaylistPos(1));
        Assert.Equal("Three", _player.Current?.Track.Title);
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

    /// <summary>The server converts the track while it plays: mpv has only the first parts, and a stream can begin part-way.</summary>
    [Fact]
    public void AConvertedTrack_KeepsItsLengthAndPlaysWhereItIsDraggedTo()
    {
        Converts(copied: false);
        _player.Play(_tracks, _ => null);
        Loaded(has: 5);
        Assert.Equal(200, _player.Duration);
        Assert.Equal($"{Path(1)}/0", _engine.Playlist[1].AbsolutePath);

        _player.Seek(150.4);
        Loaded(has: 5);
        _player.Handle(new EngineEvent.TimePos(1));
        Assert.Equal($"{Path(0)}/150", _engine.Playlist[0].AbsolutePath);
        Assert.Equal(151, _player.Position);
        Assert.Equal(200, _player.Duration);

        _player.Seek(20); // before the stream's start
        Assert.Equal($"{Path(0)}/20", _engine.Playlist[0].AbsolutePath);
        _player.Seek(200); // the end: the last second plays
        Assert.Equal($"{Path(0)}/199", _engine.Playlist[0].AbsolutePath);
        Loaded(has: 1);
        Assert.DoesNotContain(_engine.Calls, c => c.StartsWith("seek"));
        _api.Received(1).LogPlay(Arg.Any<LogPlayRequest>(), Arg.Any<CancellationToken>());

        _player.Handle(new EngineEvent.PlaylistPos(1));
        _player.Handle(new EngineEvent.TimePos(1));
        Assert.Equal(1, _player.Index);
        Assert.Equal(1, _player.Position);
    }

    /// <summary>A copied track always begins at 0, and the copy can still be running.</summary>
    [Fact]
    public void ADragAheadInACopiedTrack_WaitsForTheCopyAndStaysPaused()
    {
        Converts(copied: true);
        var playlist = "#EXTINF:200.0,\na.m4s\n";
        _api.StreamPlaylist(Arg.Any<Uri>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(playlist));
        _player.Play(_tracks, _ => null);
        Loaded(has: 10);
        _engine.Calls.Clear();

        _player.Seek(150);
        _player.Toggle();
        Assert.True(_player.Paused);
        Assert.DoesNotContain(_engine.Calls, c => c.StartsWith("replace") || c.StartsWith("seek"));

        playlist += "#EXT-X-ENDLIST\n";
        _time.Advance(TimeSpan.FromSeconds(0.5));
        Loaded(has: 200);
        Assert.Contains($"replace {Path(0)}/0", _engine.Calls);
        Assert.Contains("seek 150", _engine.Calls);
        Assert.DoesNotContain("play", _engine.Calls);
        Assert.True(_player.Paused);
        Assert.Equal(150, _player.Position);
    }

    /// <summary>A bitrate is picked: each link ends with the second its stream begins at (0 for a copied track).</summary>
    private void Converts(bool copied)
    {
        _player.Bitrate = 192;
        _api.Stream(Arg.Any<Guid>(), "hls:fmp4", "aac:192", Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(ci =>
        {
            var start = copied ? 0 : ci.ArgAt<int>(3);
            return Task.FromResult(new StreamDto
            {
                Link = $"http://localhost:9999/stream/{ci.ArgAt<Guid>(0)}/{start}", Delivery = "hls:fmp4", Container = "fmp4",
                Codec = "aac", SourceCodec = "flac", Transcoded = !copied, Start = start,
            });
        });
    }

    private void Loaded(double has)
    {
        _player.Handle(new EngineEvent.Idle(false));
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.Duration(has));
    }

    /// <summary>mpv says that a track ended when its server goes away in the middle of it.</summary>
    [Fact]
    public void ATrackThatIsCutOff_CarriesOnWhereItWas()
    {
        _player.Play(_tracks, _ => null);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(50));
        _engine.Calls.Clear();

        _player.Handle(new EngineEvent.EndFile(null));
        _player.Handle(new EngineEvent.FileLoaded());

        Assert.Equal(0, _player.Index);
        Assert.Contains($"replace {Path(0)}", _engine.Calls);
        Assert.Contains("seek 50", _engine.Calls);

        // It ends there again: the file is that short.
        _player.Handle(new EngineEvent.EndFile(null));
        _player.Handle(new EngineEvent.PlaylistPos(1));
        Assert.Equal(1, _player.Index);
    }

    /// <summary>A PC that wakes up can have no sound device for a moment: mpv then ends the track, also a paused one.</summary>
    [Theory]
    [InlineData("audio output initialization failed")]
    [InlineData(null)]
    public void PausedMusic_StaysPausedWhenTheEngineLosesTheTrack(string? error)
    {
        _player.Play(_tracks, _ => null);
        _player.Handle(new EngineEvent.FileLoaded());
        _player.Handle(new EngineEvent.TimePos(50));
        _player.Handle(new EngineEvent.Pause(true));
        _engine.Calls.Clear();

        _player.Handle(new EngineEvent.EndFile(error));
        _player.Handle(new EngineEvent.Idle(true));
        _time.Advance(TimeSpan.FromSeconds(10));
        _player.Handle(new EngineEvent.FileLoaded());

        Assert.True(_player.Paused);
        Assert.DoesNotContain("play", _engine.Calls);
        Assert.Equal(0, _player.Index);
        Assert.Equal(50, _player.Position);
    }

    /// <summary>The server is away when the next track's link is asked for, and back when its turn comes.</summary>
    [Fact]
    public void NoLinkForTheNextTrack_LetsThisOnePlayToItsEnd()
    {
        var link = _api.Stream(_tracks[1].Id, "", "").Result;
        _api.Stream(_tracks[1].Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new CoralApiException(new ApiError { Error = "away" }), _ => link);
        _player.Play(_tracks, _ => null);
        _player.Handle(new EngineEvent.FileLoaded());
        Assert.DoesNotContain("stop", _engine.Calls);
        Assert.Null(_player.Error);

        _player.Handle(new EngineEvent.TimePos(_player.Duration));
        _player.Handle(new EngineEvent.EndFile(null));
        _player.Handle(new EngineEvent.Idle(true));

        Assert.Equal(1, _player.Index);
        Assert.Equal($"replace {Path(1)}", _engine.Calls.Last(c => c.StartsWith("replace")));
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
