using Coral.Dto.RemoteControl;
using Coral.Services.RemoteControl;
using Xunit;

namespace Coral.Services.Tests;

public class PlaybackSessionsTests
{
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Phone = Guid.NewGuid();
    private static readonly Guid Desktop = Guid.NewGuid();
    private static readonly Guid Web = Guid.NewGuid();
    private static readonly DateTimeOffset T0 = new(2026, 12, 4, 12, 0, 0, TimeSpan.Zero);

    private static readonly List<KnownPlaybackDevice> Known =
    [
        new(Phone, "iPhone 17 Pro", PlaybackDeviceKind.Phone, T0),
        new(Desktop, "satellite", PlaybackDeviceKind.Desktop, T0.AddMinutes(-5)),
        new(Web, "Firefox on macOS", PlaybackDeviceKind.Web, T0.AddMinutes(-10)),
    ];

    private readonly PlaybackSessions _sessions = new();

    private static QueueItemDto Item(Guid? trackId = null) => new(Guid.NewGuid(), trackId ?? Guid.NewGuid(), false, null, null);

    private static PlaybackStateReportDto Report(Guid? currentItemId, bool playing, int positionMs = 0) =>
        new(currentItemId, null, playing, positionMs, false, null, RepeatMode.Off, false, 0.5, null);

    private void Register(Guid device, string connection = "c", bool canPlay = true) =>
        _sessions.Register(User, device, connection + device, canPlay, supportsVolume: false, Known, T0);

    /// <summary>The desktop plays a two-track queue, from the start.</summary>
    private List<QueueItemDto> DesktopPlaying()
    {
        Register(Phone);
        Register(Desktop);
        var queue = new List<QueueItemDto> { Item(), Item() };
        _sessions.ReportQueue(User, Desktop, queue, T0);
        _sessions.ReportState(User, Desktop, Report(queue[0].ItemId, playing: true), null, T0);
        return queue;
    }

    [Fact]
    public void PlayingOnItsOwn_MakesADeviceActive_QueueBeforeState()
    {
        Register(Phone);
        Register(Desktop);
        var queue = new List<QueueItemDto> { Item() };

        Assert.Empty(_sessions.ReportQueue(User, Desktop, queue, T0));   // not active yet: held back
        var messages = _sessions.ReportState(User, Desktop, Report(queue[0].ItemId, playing: true), null, T0);

        Assert.Equal(
            [PlaybackHubMethods.QueueChanged, PlaybackHubMethods.DevicesChanged, PlaybackHubMethods.StateChanged],
            messages.Select(m => m.Method));
        var state = (PlaybackStateDto)messages.Last().Argument!;
        Assert.Equal(Desktop, state.ActiveDeviceId);
        Assert.Equal(1, state.QueueRevision);
        Assert.Null(state.Volume);   // the desktop said it can't set volume
    }

    [Fact]
    public void PausedReport_FromAnotherDevice_IsIgnored()
    {
        DesktopPlaying();
        Assert.Empty(_sessions.ReportState(User, Phone, Report(null, playing: false), null, T0));
    }

    [Fact]
    public void PlayingElsewhere_StopsThePreviousPlayer()
    {
        DesktopPlaying();
        var messages = _sessions.ReportState(User, Phone, Report(null, playing: true), null, T0.AddSeconds(5));

        var stop = messages.Single(m => m.Method == PlaybackHubMethods.Stop);
        Assert.Equal(Desktop, stop.DeviceId);
    }

    [Fact]
    public void Transfer_SendsTheQueueAndPosition_ThenStopsTheOldPlayerWhenTheTargetReports()
    {
        var queue = DesktopPlaying();

        var takeOver = _sessions.Transfer(User, Phone, play: true, T0.AddSeconds(30)).Single();
        Assert.Equal(PlaybackHubMethods.TakeOver, takeOver.Method);
        Assert.Equal(Phone, takeOver.DeviceId);
        var payload = (TakeOverDto)takeOver.Argument!;
        Assert.Equal(30_000, payload.State.PositionMs);   // played on for 30 s since the last report
        Assert.Equal(queue.Select(i => i.ItemId), payload.Queue.Items.Select(i => i.ItemId));

        // The old player isn't stopped until the target has started
        var started = _sessions.ReportState(User, Phone, Report(queue[0].ItemId, playing: true, 30_000), null, T0.AddSeconds(31));
        Assert.Equal(Desktop, started.Single(m => m.Method == PlaybackHubMethods.Stop).DeviceId);
        Assert.Equal(Phone, ((PlaybackStateDto)started.Last().Argument!).ActiveDeviceId);
    }

    [Fact]
    public void Transfer_TimesOut_AndTheOldPlayerKeepsPlaying()
    {
        DesktopPlaying();
        _sessions.Transfer(User, Phone, play: true, T0);

        Assert.Empty(_sessions.Tick(T0.AddSeconds(9)));
        var failed = _sessions.Tick(T0.AddSeconds(10)).Single();

        Assert.Equal(PlaybackHubMethods.TransferFailed, failed.Method);
        var dto = Assert.IsType<TransferFailedDto>(failed.Argument);
        Assert.Equal((Phone, TransferFailureReason.Timeout), (dto.DeviceId, dto.Reason));
        Assert.NotEqual(Guid.Empty, dto.TransferId);
        Assert.Equal(Desktop, _sessions.Snapshot(User, T0.AddSeconds(10))!.State.ActiveDeviceId);
    }

    [Fact]
    public void TimedOutTransfer_TheTargetWakingUpLater_IsStopped_AndTheOldPlayerStaysActive()
    {
        // Linux QA: the target was frozen, B was told "didn't respond", then the target woke up and played
        var queue = DesktopPlaying();
        var takeOver = (TakeOverDto)_sessions.Transfer(User, Phone, play: true, T0).Single().Argument!;
        Assert.NotEqual(Guid.Empty, takeOver.TransferId);
        var failed = (TransferFailedDto)_sessions.Tick(T0.AddSeconds(10)).Single().Argument!;
        Assert.Equal(takeOver.TransferId, failed.TransferId);

        var late = _sessions.ReportState(User, Phone,
            Report(queue[0].ItemId, playing: true) with { TransferId = takeOver.TransferId }, null, T0.AddSeconds(16));

        var stop = Assert.Single(late);
        Assert.Equal(PlaybackHubMethods.Stop, stop.Method);
        Assert.Equal(Phone, stop.DeviceId);
        var state = _sessions.Snapshot(User, T0.AddSeconds(16))!.State;
        Assert.Equal(Desktop, state.ActiveDeviceId);
        Assert.True(state.IsPlaying);
    }

    [Fact]
    public void Transfer_TheTargetReportingItsTransferId_TakesOver()
    {
        var queue = DesktopPlaying();
        var takeOver = (TakeOverDto)_sessions.Transfer(User, Phone, play: true, T0).Single().Argument!;

        var started = _sessions.ReportState(User, Phone,
            Report(queue[0].ItemId, playing: true) with { TransferId = takeOver.TransferId }, null, T0.AddSeconds(2));

        Assert.Equal(Desktop, started.Single(m => m.Method == PlaybackHubMethods.Stop).DeviceId);
        Assert.Equal(Phone, _sessions.Snapshot(User, T0.AddSeconds(2))!.State.ActiveDeviceId);
    }

    [Fact]
    public void DeclinedTransfer_FailsAtOnce_WithTheReason()
    {
        DesktopPlaying();
        Register(Web);
        _sessions.Transfer(User, Web, play: true, T0);

        var failed = _sessions.DeclineTakeOver(User, Web, PlaybackProblemReason.NeedsUserGesture, T0).Single();

        var dto = Assert.IsType<TransferFailedDto>(failed.Argument);
        Assert.Equal((Web, TransferFailureReason.NeedsUserGesture), (dto.DeviceId, dto.Reason));
    }

    [Fact]
    public void Transfer_Refused_ToOfflineOrRemoteOnlyDevices()
    {
        Register(Phone);
        Register(Web, canPlay: false);

        Assert.Equal(PlaybackErrorCodes.DeviceOffline,
            Assert.Throws<PlaybackRequestException>(() => _sessions.Transfer(User, Desktop, true, T0)).Code);
        Assert.Equal(PlaybackErrorCodes.CannotPlay,
            Assert.Throws<PlaybackRequestException>(() => _sessions.Transfer(User, Web, true, T0)).Code);
    }

    [Fact]
    public void Transfer_WithNothingQueued_MakesTheTargetAnIdlePlayer_AndCommandsFollowIt()
    {
        Register(Phone);
        Register(Desktop, canPlay: false);

        var takeOver = _sessions.Transfer(User, Phone, play: true, T0).Single();
        var payload = (TakeOverDto)takeOver.Argument!;
        Assert.Equal(Phone, takeOver.DeviceId);
        Assert.Empty(payload.Queue.Items);
        Assert.False(payload.Play);

        // Sent right after the Transfer, before the phone has reported: goes to the phone
        var play = new PlaybackCommandDto(PlaybackCommandKind.PlayTracks, TrackIds: [Guid.NewGuid()]);
        Assert.Equal(Phone, _sessions.Command(User, play, T0).Single().DeviceId);

        _sessions.ReportState(User, Phone, Report(null, playing: false), null, T0.AddSeconds(1));
        Assert.Equal(Phone, _sessions.Snapshot(User, T0.AddSeconds(1))!.State.ActiveDeviceId);
    }

    [Fact]
    public void Commands_GoToTheActivePlayer_OrAreRefusedWithoutOne()
    {
        Register(Phone);
        Assert.Equal(PlaybackErrorCodes.NoActivePlayer,
            Assert.Throws<PlaybackRequestException>(() =>
                _sessions.Command(User, new PlaybackCommandDto(PlaybackCommandKind.Pause), T0)).Code);

        DesktopPlaying();
        var routed = _sessions.Command(User, new PlaybackCommandDto(PlaybackCommandKind.Seek, PositionMs: 5000), T0).Single();
        Assert.Equal(Desktop, routed.DeviceId);
        Assert.Equal(PlaybackHubMethods.ExecuteCommand, routed.Method);
    }

    [Fact]
    public void ActivePlayerOffline_StaysActiveForTheGrace_ThenNothingPlays_ButTheQueueStays()
    {
        var queue = DesktopPlaying();   // reported playing at 0:00, at T0
        _sessions.Disconnect(User, Desktop, "c" + Desktop, T0.AddSeconds(12));

        Assert.Empty(_sessions.Tick(T0.AddSeconds(31)));
        var expired = _sessions.Tick(T0.AddSeconds(32));

        var state = (PlaybackStateDto)expired.Single(m => m.Method == PlaybackHubMethods.StateChanged).Argument!;
        Assert.Null(state.ActiveDeviceId);
        Assert.False(state.IsPlaying);
        Assert.Equal(12_000, state.PositionMs);   // where it dropped off, not after the grace
        // Any device can carry on from there
        var takeOver = (TakeOverDto)_sessions.Transfer(User, Phone, true, T0.AddSeconds(60)).Single().Argument!;
        Assert.Equal(queue[0].ItemId, takeOver.State.CurrentItemId);
        Assert.Equal(12_000, takeOver.State.PositionMs);
    }

    [Fact]
    public void ReconnectWithinTheGrace_KeepsThePlayerActive()
    {
        DesktopPlaying();
        _sessions.Disconnect(User, Desktop, "c" + Desktop, T0);
        Register(Desktop, connection: "again");

        Assert.Empty(_sessions.Tick(T0.AddSeconds(30)));
        Assert.Equal(Desktop, _sessions.Snapshot(User, T0)!.State.ActiveDeviceId);
    }

    [Fact]
    public void ThePlayerLeaves_PlaybackEndsAtOnce_PausedWhereItWas()
    {
        var queue = DesktopPlaying();   // reported playing at 0:00, at T0
        var messages = _sessions.Leave(User, Desktop, "c" + Desktop, T0.AddSeconds(7));

        Assert.Equal([PlaybackHubMethods.StateChanged, PlaybackHubMethods.DevicesChanged], messages.Select(m => m.Method));
        var state = (PlaybackStateDto)messages[0].Argument!;
        Assert.Null(state.ActiveDeviceId);
        Assert.False(state.IsPlaying);
        Assert.Equal(7_000, state.PositionMs);
        Assert.Equal(queue[0].ItemId, state.CurrentItemId);
        var desktop = ((List<PlaybackDeviceDto>)messages[1].Argument!).Single(d => d.Id == Desktop);
        Assert.False(desktop.IsOnline);
        Assert.False(desktop.IsActive);
        // The socket closes after the beacon: nothing more
        Assert.Empty(_sessions.Disconnect(User, Desktop, "c" + Desktop, T0.AddSeconds(8)));
        Assert.Empty(_sessions.Tick(T0.AddSeconds(60)));
    }

    [Fact]
    public void LeaveAfterDisconnect_EndsTheGraceAtOnce()
    {
        DesktopPlaying();
        _sessions.Disconnect(User, Desktop, "c" + Desktop, T0.AddSeconds(3));

        var messages = _sessions.Leave(User, Desktop, "c" + Desktop, T0.AddSeconds(4));

        var state = (PlaybackStateDto)messages.Single(m => m.Method == PlaybackHubMethods.StateChanged).Argument!;
        Assert.Null(state.ActiveDeviceId);
        Assert.Equal(3_000, state.PositionMs);   // where it dropped off
        Assert.Empty(_sessions.Tick(T0.AddSeconds(30)));
    }

    [Fact]
    public void OneOfTwoTabsLeaves_TheDeviceStaysOnlineAndActive()
    {
        DesktopPlaying();
        Register(Desktop, connection: "tab2");

        Assert.Empty(_sessions.Leave(User, Desktop, "c" + Desktop, T0.AddSeconds(1)));

        var desktop = _sessions.Snapshot(User, T0.AddSeconds(1))!.Devices.Single(d => d.Id == Desktop);
        Assert.True(desktop.IsOnline);
        Assert.True(desktop.IsActive);
    }

    [Fact]
    public void LeaveWithAnUnknownConnection_AfterTheDeviceIsBack_ChangesNothing()
    {
        DesktopPlaying();
        _sessions.Disconnect(User, Desktop, "c" + Desktop, T0);
        Register(Desktop, connection: "reloaded");

        Assert.Empty(_sessions.Leave(User, Desktop, "c" + Desktop, T0.AddSeconds(1)));
        Assert.Equal(Desktop, _sessions.Snapshot(User, T0.AddSeconds(1))!.State.ActiveDeviceId);
    }

    [Fact]
    public void ThePlayerComesBackWithinTheGrace_ItIsThePlayerAgain_Paused()
    {
        var queue = DesktopPlaying();
        _sessions.Leave(User, Desktop, "c" + Desktop, T0.AddSeconds(7));

        var result = _sessions.Register(User, Desktop, "reloaded", true, false, Known, T0.AddSeconds(12));

        Assert.Equal(Desktop, result.Snapshot.State.ActiveDeviceId);
        Assert.False(result.Snapshot.State.IsPlaying);
        Assert.Equal(7_000, result.Snapshot.State.PositionMs);
        Assert.Equal(queue.Select(i => i.ItemId), result.Snapshot.Queue.Items.Select(i => i.ItemId));
        var pushed = (PlaybackStateDto)result.Messages.Single(m => m.Method == PlaybackHubMethods.StateChanged).Argument!;
        Assert.Equal(Desktop, pushed.ActiveDeviceId);
        Assert.True(result.Snapshot.Devices.Single(d => d.Id == Desktop).IsActive);
    }

    [Fact]
    public void ThePlayerComesBackAfterTheGrace_NothingPlays()
    {
        DesktopPlaying();
        _sessions.Leave(User, Desktop, "c" + Desktop, T0);

        var result = _sessions.Register(User, Desktop, "later", true, false, Known, T0 + PlaybackSessions.OfflineGrace);

        Assert.Null(result.Snapshot.State.ActiveDeviceId);
        Assert.DoesNotContain(result.Messages, m => m.Method == PlaybackHubMethods.StateChanged);
    }

    [Fact]
    public void ThePlayerComesBack_AfterAnotherDevicePlayed_DoesNotTakeOver()
    {
        DesktopPlaying();
        _sessions.Leave(User, Desktop, "c" + Desktop, T0);
        _sessions.ReportState(User, Phone, Report(null, playing: true), null, T0.AddSeconds(1));
        _sessions.ReportState(User, Phone, Report(null, playing: false), null, T0.AddSeconds(2));

        var result = _sessions.Register(User, Desktop, "reloaded", true, false, Known, T0.AddSeconds(3));

        Assert.Equal(Phone, result.Snapshot.State.ActiveDeviceId);
    }

    [Fact]
    public void ADeviceThatIsNotThePlayerLeaves_ItGoesOffline_ThePlayerStays()
    {
        DesktopPlaying();

        var messages = _sessions.Leave(User, Phone, "c" + Phone, T0.AddSeconds(1));

        var devices = (List<PlaybackDeviceDto>)messages.Single().Argument!;
        Assert.False(devices.Single(d => d.Id == Phone).IsOnline);
        Assert.Equal(Desktop, _sessions.Snapshot(User, T0.AddSeconds(1))!.State.ActiveDeviceId);
    }

    [Fact]
    public void ADeviceWithSeveralConnections_StaysOnlineUntilTheLastCloses()
    {
        Register(Web, connection: "tab1");
        Register(Web, connection: "tab2");

        Assert.Empty(_sessions.Disconnect(User, Web, "tab1" + Web, T0));
        Assert.True(_sessions.Snapshot(User, T0)!.Devices.Single(d => d.Id == Web).IsOnline);

        _sessions.Disconnect(User, Web, "tab2" + Web, T0);
        Assert.False(_sessions.Snapshot(User, T0)!.Devices.Single(d => d.Id == Web).IsOnline);
    }

    [Fact]
    public void Devices_ListedMostRecentlyActiveFirst_WithOnlineAndActive()
    {
        DesktopPlaying();
        var devices = _sessions.Snapshot(User, T0)!.Devices;

        Assert.Equal([Phone, Desktop, Web], devices.Select(d => d.Id));
        Assert.Equal([true, true, false], devices.Select(d => d.IsOnline));
        Assert.Equal([false, true, false], devices.Select(d => d.IsActive));
        Assert.Equal("satellite", devices[1].Name);
    }

    [Fact]
    public void Problems_AreStampedWithTheReportingDevice()
    {
        Register(Phone);
        var problem = new PlaybackProblemDto(Guid.Empty, null, PlaybackProblemReason.NotDownloaded, null);

        var sent = _sessions.ReportProblem(User, Phone, problem).Single();

        Assert.Null(sent.DeviceId);   // to every device of the user
        Assert.Equal(Phone, ((PlaybackProblemDto)sent.Argument!).DeviceId);
    }

    [Fact]
    public void Users_OnlySeeTheirOwnDevices()
    {
        DesktopPlaying();
        var other = Guid.NewGuid();
        Assert.Null(_sessions.Snapshot(other, T0));
        Assert.Throws<PlaybackRequestException>(() => _sessions.Command(other, new PlaybackCommandDto(PlaybackCommandKind.Pause), T0));
    }
}
