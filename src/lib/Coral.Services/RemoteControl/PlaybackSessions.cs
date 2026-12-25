using Coral.Dto.RemoteControl;

namespace Coral.Services.RemoteControl;

/// <summary>A message for a user's devices: every connection of the user (DeviceId null), or of one device.</summary>
public record PlaybackMessage(Guid UserId, Guid? DeviceId, string Method, object? Argument);

/// <summary>One of the user's devices as the database knows it.</summary>
public record KnownPlaybackDevice(Guid Id, string Name, PlaybackDeviceKind Kind, DateTimeOffset LastActiveAt);

public record RegisterResult(PlaybackSnapshotDto Snapshot, List<PlaybackMessage> Messages);

/// <summary>A request the hub refuses, with a code clients can act on.</summary>
public class PlaybackRequestException(string code) : Exception(code)
{
    public string Code { get; } = code;
}

public static class PlaybackHubMethods
{
    public const string DevicesChanged = nameof(DevicesChanged);
    public const string StateChanged = nameof(StateChanged);
    public const string QueueChanged = nameof(QueueChanged);
    public const string ExecuteCommand = nameof(ExecuteCommand);
    public const string TakeOver = nameof(TakeOver);
    public const string Stop = nameof(Stop);
    public const string TransferFailed = nameof(TransferFailed);
    public const string Problem = nameof(Problem);
}

public static class PlaybackErrorCodes
{
    public const string NoActivePlayer = nameof(NoActivePlayer);
    public const string DeviceOffline = nameof(DeviceOffline);
    public const string CannotPlay = nameof(CannotPlay);
    public const string NotRegistered = nameof(NotRegistered);
}

/// <summary>
/// Remote control state for every user: which of their devices are online, which one plays, and its queue and
/// state. Not thread-safe: the caller runs one call at a time, in order, and sends each call's messages before the
/// next. That keeps every user's pushes in order (a QueueChanged always before the StateChanged that refers to it).
/// See docs/plans/remote-control-api.md.
/// </summary>
public class PlaybackSessions
{
    public static readonly TimeSpan OfflineGrace = TimeSpan.FromSeconds(20);
    public static readonly TimeSpan TransferTimeout = TimeSpan.FromSeconds(10);

    private class LiveDevice
    {
        public HashSet<string> Connections { get; } = new();
        public bool CanPlay { get; set; } = true;
        public bool SupportsVolume { get; set; }
        /// <summary>A queue the device reported before it became the active player.</summary>
        public List<QueueItemDto>? PendingQueue { get; set; }
    }

    private record LeftPlayer(Guid DeviceId, DateTimeOffset At);

    private record PendingTransfer(Guid Id, Guid TargetId, DateTimeOffset StartedAt);

    private class UserSession
    {
        public List<KnownPlaybackDevice> Known { get; set; } = new();
        public Dictionary<Guid, LiveDevice> Live { get; } = new();
        public Guid? ActiveId { get; set; }
        public DateTimeOffset? ActiveOfflineSince { get; set; }
        public PendingTransfer? Transfer { get; set; }
        public PlaybackStateDto State { get; set; } = null!;
        public List<QueueItemDto> Queue { get; set; } = new();
        public long QueueRevision { get; set; }
        /// <summary>The player whose page closed (Leave), and when: it gets playback back if it registers within the grace.</summary>
        public LeftPlayer? Left { get; set; }
    }

    private readonly Dictionary<Guid, UserSession> _users = new();

    /// <summary>A device of any user plays.</summary>
    public bool AnyPlaying => _users.Values.Any(u => u.State.IsPlaying);

    private UserSession Session(Guid userId, DateTimeOffset now)
    {
        if (!_users.TryGetValue(userId, out var session))
        {
            session = new UserSession
            {
                State = new PlaybackStateDto(0, null, 0, null, null, false, 0, now, now, false, null,
                    RepeatMode.Off, false, null, null),
            };
            _users[userId] = session;
        }
        return session;
    }

    public RegisterResult Register(Guid userId, Guid deviceId, string connectionId, bool canPlay, bool supportsVolume,
        List<KnownPlaybackDevice> knownDevices, DateTimeOffset now)
    {
        var session = Session(userId, now);
        session.Known = knownDevices;
        if (!session.Live.TryGetValue(deviceId, out var live))
        {
            live = new LiveDevice();
            session.Live[deviceId] = live;
        }
        live.Connections.Add(connectionId);
        live.CanPlay = canPlay;
        live.SupportsVolume = supportsVolume;
        if (session.ActiveId == deviceId)
            session.ActiveOfflineSince = null;

        var messages = new List<PlaybackMessage>();
        if (session.Left is { } left && left.DeviceId == deviceId)
        {
            session.Left = null;
            if (session.ActiveId == null && now - left.At < OfflineGrace)
                messages.Add(Resume(userId, session, deviceId, now));
        }
        messages.Insert(0, DevicesChanged(userId, session));

        var snapshot = new PlaybackSnapshotDto(Devices(session), Stamp(session.State, now), QueueOf(session));
        return new RegisterResult(snapshot, messages);
    }

    /// <summary>The player whose page closed came back (a reload, the back/forward cache): it is the player again, paused, where it was.</summary>
    private static PlaybackMessage Resume(Guid userId, UserSession session, Guid deviceId, DateTimeOffset now)
    {
        session.ActiveId = deviceId;
        session.State = session.State with
        {
            Revision = session.State.Revision + 1,
            ActiveDeviceId = deviceId,
            UpdatedAt = now,
            ServerTime = now,
        };
        return new(userId, null, PlaybackHubMethods.StateChanged, session.State);
    }

    /// <summary>The user's devices changed in the database (renamed, removed).</summary>
    public List<PlaybackMessage> UpdateKnownDevices(Guid userId, List<KnownPlaybackDevice> knownDevices, DateTimeOffset now)
    {
        if (!_users.TryGetValue(userId, out var session))
            return [];
        session.Known = knownDevices;
        return [DevicesChanged(userId, session)];
    }

    public List<PlaybackMessage> Disconnect(Guid userId, Guid deviceId, string connectionId, DateTimeOffset now)
    {
        if (!_users.TryGetValue(userId, out var session) || !session.Live.TryGetValue(deviceId, out var live))
            return [];
        live.Connections.Remove(connectionId);
        if (live.Connections.Count > 0)
            return [];

        session.Live.Remove(deviceId);
        var messages = new List<PlaybackMessage>();
        if (session.Transfer is { } transfer && transfer.TargetId == deviceId)
        {
            session.Transfer = null;
            messages.Add(new(userId, null, PlaybackHubMethods.TransferFailed,
                new TransferFailedDto(deviceId, TransferFailureReason.DeviceOffline, transfer.Id)));
        }
        if (session.ActiveId == deviceId)
            session.ActiveOfflineSince = now;   // a reconnect within the grace keeps it active
        messages.Add(DevicesChanged(userId, session));
        return messages;
    }

    /// <summary>
    /// A page says it is going away (it closed, or went into the back/forward cache). Its connection goes, as in
    /// <see cref="Disconnect"/>. If that was the device's last connection and it is the active player, playback ends
    /// now, without the grace: the page will not come back on its own. A reload that registers within the grace
    /// gets it back (see <see cref="Register"/>).
    /// </summary>
    public List<PlaybackMessage> Leave(Guid userId, Guid deviceId, string connectionId, DateTimeOffset now)
    {
        if (!_users.TryGetValue(userId, out var session))
            return [];
        var messages = new List<PlaybackMessage>();
        if (session.Live.TryGetValue(deviceId, out var live))
        {
            // An unknown connection on a device that is online: it is already back (a reload that registered first)
            if (!live.Connections.Contains(connectionId))
                return [];
            messages = Disconnect(userId, deviceId, connectionId, now);
        }
        if (session.ActiveId != deviceId || session.ActiveOfflineSince is not { } since)
            return messages;

        messages.RemoveAll(m => m.Method == PlaybackHubMethods.DevicesChanged);
        messages.AddRange(EndPlayback(userId, session, since, now));
        session.Left = new LeftPlayer(deviceId, now);
        return messages;
    }

    /// <summary>The active player's queue changed. Items carry track details (resolved by the caller).</summary>
    public List<PlaybackMessage> ReportQueue(Guid userId, Guid deviceId, List<QueueItemDto> items, DateTimeOffset now)
    {
        var session = Session(userId, now);
        if (!session.Live.TryGetValue(deviceId, out var live))
            throw new PlaybackRequestException(PlaybackErrorCodes.NotRegistered);

        if (session.ActiveId != deviceId)
        {
            // It may be about to become the active player (a transfer, or playing on its own)
            live.PendingQueue = items;
            return [];
        }

        return [SetQueue(userId, session, items)];
    }

    /// <summary>
    /// A device reports its state. The active player's reports update everyone. The transfer target's first report,
    /// or a report that it's playing from any other device, makes it the active player; the previous one gets Stop.
    /// Other reports are ignored.
    /// </summary>
    public List<PlaybackMessage> ReportState(Guid userId, Guid deviceId, PlaybackStateReportDto report,
        QueueItemDto? interlude, DateTimeOffset now)
    {
        var session = Session(userId, now);
        if (!session.Live.TryGetValue(deviceId, out var live))
            throw new PlaybackRequestException(PlaybackErrorCodes.NotRegistered);

        var messages = new List<PlaybackMessage>();
        if (session.ActiveId != deviceId)
        {
            // Playing for a transfer that has ended (timed out, declined, replaced): the device woke up late, and the
            // user was already told the music stayed where it was. It stops; nothing changes.
            if (report.TransferId is { } transferId && session.Transfer?.Id != transferId)
                return [new(userId, deviceId, PlaybackHubMethods.Stop, null)];

            var isTransferTarget = session.Transfer?.TargetId == deviceId;
            if (!isTransferTarget && !report.IsPlaying)
                return [];

            var previous = session.ActiveId;
            session.ActiveId = deviceId;
            session.Left = null;
            session.ActiveOfflineSince = null;
            session.Transfer = null;
            if (previous != null)
                messages.Add(new(userId, previous, PlaybackHubMethods.Stop, null));
            if (live.PendingQueue != null)
            {
                messages.Add(SetQueue(userId, session, live.PendingQueue));
                live.PendingQueue = null;
            }
            messages.Add(DevicesChanged(userId, session));
        }

        session.State = new PlaybackStateDto(
            session.State.Revision + 1, deviceId, session.QueueRevision, report.CurrentItemId, interlude,
            report.IsPlaying, report.PositionMs, now, now, report.Shuffle, report.UnshuffledOrder, report.Repeat,
            report.Autoplay, live.SupportsVolume ? report.Volume : null, report.Context);
        messages.Add(new(userId, null, PlaybackHubMethods.StateChanged, session.State));
        return messages;
    }

    /// <summary>Routes a command from any of the user's devices to the active player.</summary>
    public List<PlaybackMessage> Command(Guid userId, PlaybackCommandDto command, DateTimeOffset now)
    {
        var session = Session(userId, now);
        // The active player; with none online, the device a transfer is going to (its TakeOver was sent first)
        var playerId = session.ActiveId is { } activeId && session.Live.ContainsKey(activeId)
            ? activeId
            : session.Transfer is { } transfer && session.Live.ContainsKey(transfer.TargetId)
                ? transfer.TargetId
                : (Guid?)null;
        if (playerId == null)
            throw new PlaybackRequestException(PlaybackErrorCodes.NoActivePlayer);
        return [new(userId, playerId, PlaybackHubMethods.ExecuteCommand, command)];
    }

    /// <summary>"Play on" the target: it gets the queue and position; the old player keeps playing until it starts.</summary>
    public List<PlaybackMessage> Transfer(Guid userId, Guid targetId, bool play, DateTimeOffset now)
    {
        var session = Session(userId, now);
        if (!session.Live.TryGetValue(targetId, out var target))
            throw new PlaybackRequestException(PlaybackErrorCodes.DeviceOffline);
        if (!target.CanPlay)
            throw new PlaybackRequestException(PlaybackErrorCodes.CannotPlay);
        // With nothing queued the target just becomes the active player, idle, ready for commands
        // (e.g. a desktop that can't play hands a Play request to another device).
        if (session.Queue.Count == 0 && session.State.Interlude == null)
            play = false;

        if (session.ActiveId == targetId && session.Live.ContainsKey(targetId))
        {
            // Already playing there
            return play && !session.State.IsPlaying
                ? [new(userId, targetId, PlaybackHubMethods.ExecuteCommand, new PlaybackCommandDto(PlaybackCommandKind.Play))]
                : [];
        }

        session.Transfer = new PendingTransfer(Guid.NewGuid(), targetId, now);
        var state = Stamp(session.State, now);
        return [new(userId, targetId, PlaybackHubMethods.TakeOver,
            new TakeOverDto(state, QueueOf(session), play, session.Transfer.Id))];
    }

    public List<PlaybackMessage> DeclineTakeOver(Guid userId, Guid deviceId, PlaybackProblemReason reason, DateTimeOffset now)
    {
        var session = Session(userId, now);
        if (session.Transfer is not { } transfer || transfer.TargetId != deviceId)
            return [];
        session.Transfer = null;
        var failure = reason == PlaybackProblemReason.NeedsUserGesture
            ? TransferFailureReason.NeedsUserGesture
            : TransferFailureReason.Declined;
        return [new(userId, null, PlaybackHubMethods.TransferFailed, new TransferFailedDto(deviceId, failure, transfer.Id))];
    }

    public List<PlaybackMessage> ReportProblem(Guid userId, Guid deviceId, PlaybackProblemDto problem) =>
        [new(userId, null, PlaybackHubMethods.Problem, problem with { DeviceId = deviceId })];

    /// <summary>Expires transfers that took too long, and active players offline for longer than the grace.</summary>
    public List<PlaybackMessage> Tick(DateTimeOffset now)
    {
        var messages = new List<PlaybackMessage>();
        foreach (var (userId, session) in _users)
        {
            if (session.Transfer is { } transfer && now - transfer.StartedAt >= TransferTimeout)
            {
                session.Transfer = null;
                messages.Add(new(userId, null, PlaybackHubMethods.TransferFailed,
                    new TransferFailedDto(transfer.TargetId, TransferFailureReason.Timeout, transfer.Id)));
            }

            if (session.ActiveOfflineSince is { } since && now - since >= OfflineGrace)
                messages.AddRange(EndPlayback(userId, session, since, now));
        }
        return messages;
    }

    /// <summary>The track every session has open now (playing or paused), and any interlude.</summary>
    public System.Collections.Immutable.ImmutableHashSet<Guid> OpenTrackIds()
    {
        var ids = System.Collections.Immutable.ImmutableHashSet.CreateBuilder<Guid>();
        foreach (var session in _users.Values)
        {
            if (session.ActiveId == null)
                continue;
            if (session.State.Interlude is { } interlude)
                ids.Add(interlude.TrackId);
            if (session.State.CurrentItemId is { } item && session.Queue.FirstOrDefault(q => q.ItemId == item) is { } current)
                ids.Add(current.TrackId);
        }
        return ids.ToImmutable();
    }

    public PlaybackSnapshotDto? Snapshot(Guid userId, DateTimeOffset now) =>
        _users.TryGetValue(userId, out var session)
            ? new PlaybackSnapshotDto(Devices(session), Stamp(session.State, now), QueueOf(session))
            : null;

    /// <summary>
    /// The active player is gone: nothing plays any more. The queue and position stay, so any device can carry on.
    /// The position is where it was when the player dropped off (`since`), not after a grace nobody heard.
    /// </summary>
    private static List<PlaybackMessage> EndPlayback(Guid userId, UserSession session, DateTimeOffset since,
        DateTimeOffset now)
    {
        var stopped = Stamp(session.State, since);
        session.State = stopped with
        {
            Revision = stopped.Revision + 1,
            ActiveDeviceId = null,
            IsPlaying = false,
            UpdatedAt = now,
            ServerTime = now,
        };
        session.ActiveId = null;
        session.ActiveOfflineSince = null;
        return
        [
            new(userId, null, PlaybackHubMethods.StateChanged, session.State),
            DevicesChanged(userId, session),
        ];
    }

    private static PlaybackMessage SetQueue(Guid userId, UserSession session, List<QueueItemDto> items)
    {
        session.Queue = items;
        session.QueueRevision++;
        return new(userId, null, PlaybackHubMethods.QueueChanged, QueueOf(session));
    }

    private static PlaybackQueueDto QueueOf(UserSession session) => new(session.QueueRevision, session.Queue);

    /// <summary>The state with the position brought up to now, as of now.</summary>
    private static PlaybackStateDto Stamp(PlaybackStateDto state, DateTimeOffset now)
    {
        var position = state.IsPlaying
            ? state.PositionMs + (int)Math.Max(0, (now - state.UpdatedAt).TotalMilliseconds)
            : state.PositionMs;
        return state with { PositionMs = position, UpdatedAt = now, ServerTime = now };
    }

    private static PlaybackMessage DevicesChanged(Guid userId, UserSession session) =>
        new(userId, null, PlaybackHubMethods.DevicesChanged, Devices(session));

    private static List<PlaybackDeviceDto> Devices(UserSession session)
    {
        var known = session.Known.ToDictionary(d => d.Id);
        return session.Known
            .Select(d => d.Id)
            .Concat(session.Live.Keys.Where(id => !known.ContainsKey(id)))
            .Select(id =>
            {
                session.Live.TryGetValue(id, out var live);
                var info = known.GetValueOrDefault(id);
                return new PlaybackDeviceDto(
                    id,
                    info?.Name ?? "Unknown device",
                    info?.Kind ?? PlaybackDeviceKind.Web,
                    IsOnline: live != null,
                    IsActive: session.ActiveId == id,
                    CanPlay: live?.CanPlay ?? true,
                    SupportsVolume: live?.SupportsVolume ?? false,
                    LastActiveAt: info?.LastActiveAt);
            })
            .ToList();
    }
}
