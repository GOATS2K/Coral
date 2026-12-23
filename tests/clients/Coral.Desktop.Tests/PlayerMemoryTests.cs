using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>After quitting, Coral has the music back where it was, paused.</summary>
public class PlayerMemoryTests : IDisposable
{
    private const string Mine = "my library";
    private readonly string _dir = Path.Combine(TestTemp.Root, "coral-memory-tests", Guid.NewGuid().ToString("N"));
    private readonly ICoralApi _api = Make.Api();
    private readonly List<QueueItem> _items = [.. Enumerable.Range(1, 4).Select(i => new QueueItem(Make.Track($"T{i}", seconds: 7200), null))];
    private readonly Queue<Action> _ui = new();

    private ResumeStore Store => new(_dir);
    private string StateFile => Path.Combine(_dir, "resume.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private sealed record Run(Player Player, FakeEngine Engine, PlayerMemory Memory);

    private Run Start(string? library = Mine)
    {
        var engine = new FakeEngine();
        var player = new Player(engine, () => _api) { Autoplay = false };
        return new Run(player, engine, new PlayerMemory(player, Store, () => library, _ui.Enqueue));
    }

    private void RunUi()
    {
        while (_ui.TryDequeue(out var action)) action();
    }

    private static Player Restored(PlayerState state, FakeEngine? engine = null, ICoralApi? api = null)
    {
        var player = new Player(engine ?? new FakeEngine(), () => api ?? Make.Api()) { Autoplay = false };
        player.Restore(state);
        return player;
    }

    [Fact]
    public void QuittingWhilePlayingComesBackPausedInTheSamePlace()
    {
        var run = Start();
        var from = new PlaybackContext(PlaybackContextKind.Playlist, Guid.NewGuid(), "Late");
        run.Player.Shuffle = true;
        run.Player.Repeat = RepeatMode.All;
        run.Player.Play(_items, 2, from);
        run.Player.PlayRecommendation(Make.Track("Like it"), null);
        run.Player.Paused = false;
        run.Player.Position = 3723.5;
        run.Memory.Dispose(); // the app's Exit

        var saved = Store.Take()!;
        Assert.Null(saved.Expected);
        Assert.Equal(Mine, saved.Library);
        var engine = new FakeEngine();
        var next = Restored(saved.Player!, engine);
        Assert.True(next.Paused);
        Assert.Equal(3723.5, next.Position);
        Assert.Equal(7200, next.Queue[0].Track.DurationInSeconds);
        Assert.Equal(run.Player.Queue.Select(q => q.Id), next.Queue.Select(q => q.Id));
        Assert.Equal("Like it", next.Current!.Track.Title);
        Assert.True(next.Current.Auto);
        Assert.Equal(from, next.Context);
        Assert.True(next.Shuffle);
        Assert.Equal(run.Player.UnshuffledOrder, next.UnshuffledOrder);
        Assert.Equal(RepeatMode.All, next.Repeat);
        // Kept, for a start that closes before the library opened.
        Assert.NotNull(Store.Take()?.Player);
    }

    [Fact]
    public async Task NothingIsOpenedOrLoggedUntilPlayIsPressed()
    {
        var engine = new FakeEngine();
        var player = Restored(new PlayerState(_items, 1, true, 3600, false, null, RepeatMode.One, false, 30, null), engine, _api);
        Assert.DoesNotContain(engine.Calls, c => c.StartsWith("replace") || c == "play");
        Assert.Contains("loop True", engine.Calls);
        Assert.Equal(100, player.Volume); // this computer's own
        await _api.DidNotReceive().Stream(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _api.DidNotReceive().LogPlay(Arg.Any<LogPlayRequest>(), Arg.Any<CancellationToken>());

        player.Seek(4000); // the seek bar, before Play
        Assert.DoesNotContain(engine.Calls, c => c.StartsWith("seek"));
        player.Toggle();
        player.Handle(new EngineEvent.FileLoaded());
        Assert.Contains($"replace /stream/{_items[1].Track.Id}", engine.Calls);
        Assert.Contains("seek 4000", engine.Calls);
        Assert.False(player.Paused);
    }

    [Fact]
    public void AKilledCoralIsAtMostAStepBehind()
    {
        var run = Start();
        run.Player.Play(_items, 1);
        RunUi();
        run.Player.Position = 5;
        Assert.Empty(_ui); // not worth a write yet
        run.Player.Position = 1000;
        RunUi();
        run.Player.Position = 1000 + PlayerMemory.Step - 1;
        Assert.Empty(_ui);
        // No Dispose. The writer is on another thread.
        Assert.True(SpinWait.SpinUntil(() => Store.Take()?.Player is { Index: 1, Position: 1000 }, TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void OnlyThePlaceIsWrittenWhileTheQueueStays()
    {
        var run = Start();
        run.Player.Play(_items);
        RunUi();
        Assert.True(SpinWait.SpinUntil(() => File.Exists(StateFile), TimeSpan.FromSeconds(10)));
        File.SetLastWriteTimeUtc(StateFile, DateTime.UnixEpoch);
        run.Player.Next();
        run.Player.Position = 500;
        run.Memory.Dispose();
        Assert.Equal(DateTime.UnixEpoch, File.GetLastWriteTimeUtc(StateFile));
        var player = Store.Take()!.Player!;
        Assert.Equal(1, player.Index);
        Assert.Equal(500, player.Position);
    }

    [Fact]
    public void SigningOutForgetsIt()
    {
        var run = Start();
        run.Player.Play(_items);
        RunUi();
        run.Player.Reset();
        run.Memory.Dispose();
        Assert.Null(Store.Take());
    }

    [Fact]
    public void WhileAnotherDevicePlaysThisComputersPlaceStays()
    {
        var run = Start();
        run.Player.Play(_items, 1);
        run.Player.Position = 1800;
        RunUi();
        run.Player.Remote = _ => { };
        run.Player.Mirror(new PlayerState([new QueueItem(Make.Track("On the phone"), null)], 0, true, 12, false, null, RepeatMode.Off, false, null, null));
        RunUi();
        run.Memory.Dispose();
        var player = Store.Take()!.Player!;
        Assert.Equal("T2", player.Queue[player.Index!.Value].Track.Title);
        Assert.Equal(1800, player.Position);
    }

    [Fact]
    public void TheRestartForAnUpdateSaysItsVersionOnce()
    {
        var run = Start();
        run.Player.Play(_items);
        run.Player.Position = 42;
        run.Memory.ExpectAtNextStart("2.2.0");
        run.Player.SetPaused(true);
        run.Memory.Dispose();
        var saved = Store.Take()!;
        Assert.Equal("2.2.0", saved.Expected);
        Assert.Equal(42, saved.Player!.Position);
        Assert.Null(Store.Take()!.Expected);
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ half a file")]
    public void AFileThatCannotBeReadIsNoMusic(string text)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(StateFile, text);
        Assert.Null(Store.Take());
    }

    [Fact]
    public void APlaceFromAnotherQueueIsIgnored()
    {
        Store.Save(new ResumeState(null, new PlayerState(_items, 2, false, 60, false, null, RepeatMode.Off, false, null, null), Mine));
        Store.SavePlace(new ResumePlace(Guid.NewGuid(), 999));
        Assert.Equal(60, Store.Take()!.Player!.Position);
    }

    // MARK: Tracks that are gone

    private static CoralApiException Gone => new(new ApiError { Error = "No such track." }, HttpStatusCode.NotFound);

    private void Remove(QueueItem item) =>
        _api.Stream(item.Track.Id, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).ThrowsAsync(Gone);

    [Fact]
    public void TheNextTrackThatExistsTakesTheMissingOnesPlace()
    {
        var player = Restored(new PlayerState(_items, 1, false, 900, false, null, RepeatMode.Off, false, null, null));
        player.KeepOnly(id => id != _items[1].Track.Id && id != _items[2].Track.Id);
        Assert.Equal("T4", player.Current!.Track.Title);
        Assert.Equal(0, player.Position);
        Assert.Equal(2, player.Queue.Count);
        player.KeepOnly(_ => false);
        Assert.Null(player.Current);
    }

    [Fact]
    public void AMissingTrackInTheQueueIsLeftOutWhenItsTurnComes()
    {
        Remove(_items[1]);
        var engine = new FakeEngine();
        var player = Restored(new PlayerState(_items, 0, false, 900, false, null, RepeatMode.Off, false, null, null), engine, _api);
        player.Toggle();
        Assert.Null(player.Error);
        Assert.DoesNotContain("stop", engine.Calls);
        Assert.Equal(["T1", "T3", "T4"], player.Queue.Select(q => q.Track.Title));
        Assert.Contains($"append /stream/{_items[2].Track.Id}", engine.Calls);

        Remove(_items[0]);
        player.Jump(0);
        Assert.Equal("T3", player.Current!.Track.Title);
        Assert.Null(player.Error);
    }

    [Fact]
    public void TheOnlyTrackMissingStillSaysWhy()
    {
        Remove(_items[0]);
        var player = Restored(new PlayerState([_items[0]], 0, false, 0, false, null, RepeatMode.Off, false, null, null), api: _api);
        player.Toggle();
        Assert.Equal("No such track.", player.Error);
    }

    // MARK: The system's media controls and Play on

    [Fact]
    public void TheMediaControlsShowThePausedTrackAtItsPlace()
    {
        var player = new Player(new FakeEngine(), () => _api) { Autoplay = false };
        var session = Substitute.For<IMediaSession>();
        using var bridge = new MediaSessionBridge(player, session, _ => null, _ => Task.FromResult(Array.Empty<byte>()), _ => Task.FromResult<string?>(null));
        player.Restore(new PlayerState(_items, 1, true, 3600, false, null, RepeatMode.Off, false, null, null));
        session.Received().SetTrack(Arg.Is<NowPlayingInfo?>(t => t!.Title == "T2"), null);
        var last = session.ReceivedCalls().Last(c => c.GetMethodInfo().Name == nameof(IMediaSession.SetState)).GetArguments();
        Assert.Equal([false, 3600d, 7200d, true], last);
    }

    [Fact]
    public async Task AnotherDeviceThatPlaysIsShownAndNotDisturbed()
    {
        var phone = Guid.NewGuid();
        var here = Guid.NewGuid();
        var theirs = new QueueItem(Make.Track("On the phone"), null);
        var hub = new FakeHub
        {
            Snapshot = FakeHubData.Snapshot([FakeHubData.Device(here, "This", PlaybackDeviceKind.Desktop), FakeHubData.Device(phone, "Phone", PlaybackDeviceKind.Phone, active: true)],
                FakeHubData.State(5, phone, theirs.Id, true, 9000), FakeHubData.Queue([theirs])),
        };
        var player = Restored(new PlayerState(_items, 1, false, 3600, false, null, RepeatMode.Off, false, null, null));
        var remote = new RemoteControl(player);
        await remote.Connect(hub, here);
        Assert.Equal(phone, remote.PlayingOn?.Id);
        Assert.Equal("On the phone", player.Current!.Track.Title);
        Assert.Empty(hub.Commands);
        Assert.Empty(hub.States);
    }
}
