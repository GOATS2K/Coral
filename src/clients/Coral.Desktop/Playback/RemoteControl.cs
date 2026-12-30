using System.Diagnostics;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.Playback;

/// <summary>A banner (the toast, two lines with the kind glyph), with an optional accent pill.</summary>
/// <param name="OpensMenu">The pill opens the Play on menu from the banner, which stays while the menu is open.</param>
public sealed record Banner(string Icon, string Title, string Detail, string? Pill = null, Action? PillAction = null, bool Sticky = false,
    bool OpensMenu = false);

/// <summary>
/// Play on (docs/plans/remote-control-api.md, draft 4): connects this computer's <see cref="Player"/> to the user's
/// other devices through the playback hub.
///
/// While this computer plays, it reports its queue and state, and runs the commands remotes send it. While another
/// device plays, the player is put in remote mode (<see cref="Player.Remote"/>): it shows that device's state and
/// its controls become commands. Hub events arrive on the thread pool and are handled on the UI thread.
/// </summary>
public sealed partial class RemoteControl : ObservableObject, IPlaybackHubEvents
{
    /// <summary>
    /// The client's own give-up, past the server's: it answers a device that doesn't respond with TransferFailed(Timeout)
    /// 10–11 s after the request (a 10 s timeout, a 1 s tick), and Failed() needs Connecting still set.
    /// </summary>
    private static readonly TimeSpan ConnectingFor = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan ProblemWindow = TimeSpan.FromSeconds(10);

    private readonly Player _player;
    private IPlaybackHub _hub = NoHub.Instance;
    private readonly SynchronizationContext? _ui;
    private CancellationTokenSource _stop = new();

    private PlaybackStateDto? _state;
    private PlaybackQueueDto? _queue;
    private IReadOnlyList<QueueItem> _items = [];
    private long _itemsRevision = -1;
    private double _anchor;
    private long _anchorAt;
    private bool _queueDirty = true;
    private bool _reportPending;
    private int _connectingVersion;
    private int _problemCount;
    private Guid? _problemDevice;
    private int _problemVersion;

    public RemoteControl(Player player)
    {
        _player = player;
        _ui = SynchronizationContext.Current;
        _player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Player.Index) or nameof(Player.Paused) or nameof(Player.Shuffle) or nameof(Player.Repeat)
                or nameof(Player.Autoplay) or nameof(Player.Volume) or nameof(Player.Context)
                or nameof(Player.Starting))
                LocalChanged();
            if (e.PropertyName is nameof(Player.Current) or nameof(Player.CanPlayHere)) OnPropertyChanged(nameof(Rows));
            // The user moved on to music here: the device that was lost doesn't start again.
            if (e.PropertyName is nameof(Player.Paused) && _lost is not null && _player is { Remote: null, Mirroring: false, Playing: true })
            {
                _lost = null;
                DismissBanner?.Invoke();
            }
        };
        _player.QueueChanged += (_, _) =>
        {
            _queueDirty = true;
            LocalChanged();
        };
        _player.Seeked += (_, _) => LocalChanged();
        _player.CantPlayHere = CantPlayHere;
        _player.RetriesHere = () => _lost is null;
    }

    /// <summary>
    /// Playing here was tried, but the audio engine didn't load. With another device online, a pill opens this menu.
    /// </summary>
    private void CantPlayHere() =>
        Notify?.Invoke(new Banner(Glyph(PlaybackDeviceKind.Desktop), "This computer can’t play audio",
            // The banner names libmpv and what went wrong; on Linux, the package manager.
            ViewModels.AudioEngineDialog.BannerFor(_player.EngineFailure, OperatingSystem.IsLinux()),
            NoOtherDevices ? null : "Play on…", NoOtherDevices ? null : () => MenuRequested?.Invoke(), OpensMenu: true));

    /// <summary>The banner's "Play on…" pill: the window opens the Play on menu from it.</summary>
    public event Action? MenuRequested;

    /// <summary>A failed transfer closes the Play on menu (player bar or banner) before its banner shows.</summary>
    public event Action? MenuClosing;

    /// <summary>
    /// A row was picked: the menu (and the banner it came from) closes now, after the pick has run. Closing it from the
    /// row's Click instead dropped the pick: Button raises Click before running its Command, and the closed
    /// popup's Command binding had gone by then.
    /// </summary>
    public event Action? RowPicked;

    /// <summary>The device whose "went offline" banner is up: it goes when the device comes back.</summary>
    private Guid? _offlineBanner;

    /// <summary>
    /// It was playing when the server went away. A restarted server doesn't know that, so this computer has the music
    /// carry on there. Until then nothing starts here by itself.
    /// </summary>
    private PlaybackDeviceDto? _lost;
    private long _lostAt;

    /// <summary>The server restarted since. If it only lost this computer, it knows better: the music there ended.</summary>
    private bool _restarted;
    private int _lostVersion;

    /// <summary>The device the music is being carried on at, not picked by the user.</summary>
    private PlaybackDeviceDto? _resuming;

    /// <summary>How long a device that is still playing gets to say so, once the server is back.</summary>
    internal static TimeSpan LostFor { get; set; } = TimeSpan.FromSeconds(5);

    /// <summary>After a longer break nothing starts by itself: nobody may expect music there any more.</summary>
    private static readonly TimeSpan ResumesWithin = TimeSpan.FromMinutes(10);

    /// <summary>This computer's device id (from sign-in).</summary>
    public Guid ThisDevice { get; private set; }

    /// <summary>Shows a banner (the shell's toast).</summary>
    public Action<Banner>? Notify { get; set; }

    /// <summary>Takes the "went offline" banner away once anything plays.</summary>
    public Action? DismissBanner { get; set; }

    [ObservableProperty] private bool _connected;
    [ObservableProperty] private IReadOnlyList<PlaybackDeviceDto> _devices = [];
    /// <summary>The other device playing now; null while this computer plays or nothing does.</summary>
    [ObservableProperty] private PlaybackDeviceDto? _playingOn;
    /// <summary>The device a transfer is waiting on, for up to 10 s.</summary>
    [ObservableProperty] private Guid? _connecting;

    partial void OnDevicesChanged(IReadOnlyList<PlaybackDeviceDto> value)
    {
        if (_offlineBanner is { } gone && value.Any(d => d.Id == gone && d.IsOnline))
        {
            _offlineBanner = null;
            DismissBanner?.Invoke();
        }
        if (_lost is not null && Connected) CarryOnThere().Forget();
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(NoOtherDevices));
    }
    partial void OnPlayingOnChanged(PlaybackDeviceDto? value)
    {
        OnPropertyChanged(nameof(Rows));
        OnPropertyChanged(nameof(ShowsVolume));
        OnPropertyChanged(nameof(ShowsBarVolume));
        OnPropertyChanged(nameof(IsElsewhere));
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(PlayingGlyph));
    }
    partial void OnConnectingChanged(Guid? value) => OnPropertyChanged(nameof(Rows));

    public bool IsElsewhere => PlayingOn is not null;

    /// <summary>"Play on, playing on &lt;device&gt;" (the control's label).</summary>
    public string Label => $"Play on, playing on {PlayingOn?.Name ?? "this computer"}";

    public string? PlayingGlyph => PlayingOn is { } d ? Glyph(d.Kind) : null;

    /// <summary>Nobody else to play on: the menu says how to get one.</summary>
    public bool NoOtherDevices => !Devices.Any(d => d.Id != ThisDevice && d.CanPlay && d.IsOnline);

    /// <summary>Clicking a menu row.</summary>
    [CommunityToolkit.Mvvm.Input.RelayCommand]
    private Task Pick(DeviceRow row)
    {
        Console.Error.WriteLine($"[PlayOn] pick {row.Name} ({row.Id.ToString()[..8]}){(row.IsActive ? ", already playing" : row.CantPlay ? ", can't play" : "")}");
        var picked = row.IsActive || row.CantPlay ? Task.CompletedTask
            // This computer can't play, so the device plays what was just tried here.
            : !_player.CanPlayHere && PlayingOn is null && _player.Attempted is { } attempted ? PlayOn(row.Id, attempted)
            : PlayOn(row.Id);
        RowPicked?.Invoke();
        return picked;
    }

    /// <summary>The commands to send once the device picked from the banner's menu has taken over.</summary>
    private PlayAfterTransfer? _afterTransfer;
    private sealed record PlayAfterTransfer(Guid Device, IReadOnlyList<PlaybackCommandDto> Commands);

    /// <summary>Takes over there (without playing the old queue), then plays <paramref name="commands"/>.</summary>
    public Task PlayOn(Guid deviceId, IReadOnlyList<PlaybackCommandDto> commands)
    {
        _afterTransfer = new PlayAfterTransfer(deviceId, commands);
        DismissBanner?.Invoke();
        return PlayOn(deviceId, playing: false);
    }

    /// <summary>There is a volume to change: here, and on another device only if it has one.</summary>
    public bool ShowsVolume => PlayingOn is not { } d || d.SupportsVolume;

    /// <summary>The player bar has room for the volume. Without it, the menu shows it under the active device.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowsBarVolume), nameof(Rows))]
    private bool _barHasVolume = true;

    public bool ShowsBarVolume => ShowsVolume && BarHasVolume;

    /// <summary>The menu's volume row changes it.</summary>
    public Player Player => _player;

    /// <summary>The device menu: this computer, then the active device, then the other online devices by when they last played, newest first. Offline devices aren't listed.</summary>
    public IReadOnlyList<DeviceRow> Rows
    {
        get
        {
            var rows = new List<DeviceRow>
            {
                new(ThisDevice, "This computer", PlaybackDeviceKind.Desktop, IsActive: PlayingOn is null && _player.Current is not null && _player.CanPlayHere,
                    CantPlay: !_player.CanPlayHere, IsConnecting: Connecting == ThisDevice, HasVolume: !BarHasVolume),
            };
            rows.AddRange(Devices
                .Where(d => d.Id != ThisDevice && d.CanPlay && d.IsOnline)
                .OrderBy(d => d.Id == PlayingOn?.Id ? 0 : 1)
                .ThenByDescending(d => d.LastActiveAt ?? DateTimeOffset.MinValue)
                .Select(d => new DeviceRow(d.Id, d.Name, d.Kind, IsActive: d.Id == PlayingOn?.Id, CantPlay: false,
                    IsConnecting: Connecting == d.Id, HasVolume: !BarHasVolume && d.SupportsVolume)));
            // The same list while nothing in it changed: new rows would end a drag of the volume at every report.
            return _rows.SequenceEqual(rows) ? _rows : _rows = rows;
        }
    }
    private List<DeviceRow> _rows = [];

    // MARK: Connection

    /// <summary>Signed in: connect to the server's playback hub as this device, and stay connected.</summary>
    public async Task Connect(IPlaybackHub hub, Guid thisDevice)
    {
        await Disconnect();
        _hub = hub;
        ThisDevice = thisDevice;
        _stop = new CancellationTokenSource();
        OnPropertyChanged(nameof(Rows));
        try
        {
            await _hub.Start(this, _stop.Token);
            await Register();
        }
        catch (OperationCanceledException)
        {
        }
    }

    /// <summary>Signed out (or switching servers): leave the hub; this computer plays on its own.</summary>
    public async Task Disconnect()
    {
        await _stop.CancelAsync();
        var hub = _hub;
        _hub = NoHub.Instance;
        if (_player.Remote is not null)
        {
            _player.Remote = null;
            MirrorNow(playing: false);
        }
        Connected = false;
        Connecting = null;
        PlayingOn = null;
        _lost = _resuming = null;
        Devices = [];
        _state = null;
        _queue = null;
        _revision = -1;
        _itemsRevision = -1;
        await hub.DisposeAsync();
    }

    /// <summary>Not connected: nothing to send to.</summary>
    private sealed class NoHub : IPlaybackHub
    {
        public static readonly NoHub Instance = new();
        public Task Start(IPlaybackHubEvents events, CancellationToken ct = default) => Task.CompletedTask;
        public Task<PlaybackSnapshotDto> Register(bool canPlay, bool supportsVolume) => throw new InvalidOperationException("Not connected.");
        public Task ReportState(PlaybackStateReportDto state) => Task.CompletedTask;
        public Task ReportQueue(IReadOnlyList<QueueItemReportDto> items) => Task.CompletedTask;
        public Task Command(PlaybackCommandDto command) => Task.CompletedTask;
        public Task Transfer(Guid deviceId, bool play) => Task.CompletedTask;
        public Task DeclineTakeOver(PlaybackProblemReason reason) => Task.CompletedTask;
        public Task ReportProblem(PlaybackProblemDto problem) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private async Task Register()
    {
        try
        {
            var answer = await _hub.Register(canPlay: _player.CanPlayHere, supportsVolume: true);
            var snapshot = new PlaybackSnapshotDto(HubMessages.Read(answer.Devices), HubMessages.Read(answer.State), HubMessages.Read(answer.Queue));
            OnUi(() =>
            {
                Connected = true;
                Devices = snapshot.Devices;
                // The server's numbers start again when it restarts: nothing from before counts as newer.
                _restarted |= snapshot.State.Revision < _revision;
                _revision = -1;
                _queue = null;
                _itemsRevision = -1;
                Queue(snapshot.Queue);
                State(snapshot.State);
                var leftHere = _player.Remote is null && snapshot.State.ActiveDeviceId == ThisDevice;
                // A previous run (quit or crashed) left its queue on the server: pick it up here, paused, rather than wipe it.
                var adopted = leftHere && _player.Current is null && _player.Queue.Count == 0 && snapshot.State.CurrentItemId is not null;
                if (adopted)
                {
                    // Not extrapolated: nothing has played since that run's last report.
                    _anchor = snapshot.State.PositionMs / 1000.0;
                    _anchorAt = Stopwatch.GetTimestamp();
                    MirrorNow(playing: false);
                    Log($"adopted the last run's queue ({_player.Queue.Count} items) at {_anchor:0.#} s, paused");
                }
                // Playing here already (before the hub came up): tell everyone.
                _queueDirty = !adopted;
                if (_player.Remote is null && _player.Playing) LocalChanged();
                // The server still has this device playing from a previous run: say it isn't.
                else if (leftHere && snapshot.State.IsPlaying) LocalChanged();
            });
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log("playback hub register", e);
        }
    }

    public void Reconnected() => Register().Forget();

    public void Disconnected(Exception? error) => OnUi(() =>
    {
        Connected = false;
        Connecting = null;
        // Remotes can't reach the player any more: stop sending into the void and show it paused here.
        if (_player.Remote is not null)
        {
            if (_state is { IsPlaying: true } && PlayingOn is { } device)
            {
                _lost = device;
                _lostAt = Stopwatch.GetTimestamp();
                _restarted = false;
                Notify?.Invoke(new Banner(Theme.Icons.CloudOff, "Can’t reach your Coral server", ""));
            }
            _player.Remote = null;
            MirrorNow(playing: false);
        }
        PlayingOn = null;
    });

    /// <summary>The server is back. When nothing plays, the device that played carries on. If it is gone, this computer offers to.</summary>
    private async Task CarryOnThere()
    {
        var version = ++_lostVersion;
        await Task.Delay(LostFor);
        OnUi(() =>
        {
            if (version != _lostVersion || _lost is not { } device || !Connected || _state?.ActiveDeviceId is not null || _player.Playing) return;
            if (!Devices.Any(d => d.Id == device.Id && d.IsOnline))
            {
                // It stays lost: back online, it can carry on.
                if (_offlineBanner != device.Id) WentOffline(device);
                return;
            }
            _lost = null;
            if (!_restarted || Stopwatch.GetElapsedTime(_lostAt) > ResumesWithin)
            {
                Stopped(device);
                return;
            }
            _resuming = device;
            PlayOn(device.Id, _player.CarryOn()).Forget();
        });
    }

    private void Stopped(PlaybackDeviceDto device) =>
        Notify?.Invoke(new Banner(Glyph(device.Kind), $"{device.Name} stopped playing", "", "Resume playback",
            () => PlayOn(device.Id, _player.CarryOn()).Forget(), Sticky: true));

    private void WentOffline(PlaybackDeviceDto device)
    {
        _offlineBanner = device.Id;
        Notify?.Invoke(new Banner(Glyph(device.Kind), $"{device.Name} went offline", "Continue here from where it stopped.",
            "Play here", () =>
            {
                _lost = null;
                _player.SetPaused(false);
            }, Sticky: true));
    }

    // MARK: State from the server

    private long _revision = -1;

    public void DevicesChanged(IReadOnlyList<PlaybackDeviceDto> message) => FromHub(message, () =>
    {
        var devices = HubMessages.Read(message);
        Devices = devices;
        if (Connecting is { } target && devices.Any(d => d.Id == target && d.IsActive)) Connecting = null;
        if (PlayingOn is { } on) PlayingOn = devices.FirstOrDefault(d => d.Id == on.Id) ?? on;
    });

    public void QueueChanged(PlaybackQueueDto queue) => FromHub(queue, () => Queue(HubMessages.Read(queue)));

    public void StateChanged(PlaybackStateDto state) => FromHub(state, () => State(HubMessages.Read(state)));

    private void Queue(PlaybackQueueDto queue)
    {
        Log($"queue q{queue.QueueRevision} {queue.Items.Count} items");
        if (_queue is { } q && queue.QueueRevision < q.QueueRevision) return;
        _queue = queue;
        if (_player.Remote is not null) MirrorNow();
    }

    private void State(PlaybackStateDto state)
    {
        Log($"state r{state.Revision} active={state.ActiveDeviceId?.ToString()[..4]} playing={state.IsPlaying} item={state.CurrentItemId?.ToString()[..4]} q{state.QueueRevision} (have r{_revision}, remote={_player.Remote is not null}, paused={_player.Paused})");
        if (state.Revision <= _revision) return;
        _revision = state.Revision;
        _state = state;
        // The active player now: reports stop carrying the transfer (another device stays active until then).
        if (state.ActiveDeviceId == ThisDevice) _transferId = null;
        if (_afterTransfer is { } after && state.ActiveDeviceId == after.Device)
        {
            _afterTransfer = null;
            SendAll(after.Commands).Forget();
        }
        _anchor = state.PositionMs / 1000.0 + (state.IsPlaying ? Math.Max(0, (state.ServerTime - state.UpdatedAt).TotalSeconds) : 0);
        _anchorAt = Stopwatch.GetTimestamp();

        if (state.ActiveDeviceId is not { } active)
        {
            if (_player.Remote is not null && PlayingOn is { } gone)
            {
                // The playing device went offline (after the server's 20 s grace): carry on from here if wanted.
                _player.Remote = null;
                MirrorNow(playing: false);
                WentOffline(gone);
            }
            PlayingOn = null;
            return;
        }
        _lost = _resuming = null;
        if (active == ThisDevice)
        {
            PlayingOn = null;
            return;
        }
        DismissBanner?.Invoke();
        // Playing here and someone else is reported active: the server sends Stop when it means it.
        if (_player.Remote is null && _player.Playing && PlayingOn is null) return;
        EnterRemote();
        PlayingOn = Devices.FirstOrDefault(d => d.Id == active) ?? new PlaybackDeviceDto(active, "Another device", PlaybackDeviceKind.Web, true, true, true, false, null);
        MirrorNow();
    }

    private void EnterRemote()
    {
        if (_player.Remote is not null) return;
        _player.Remote = c => SendToPlayer(c).Forget();
        _player.Halt();
        Tick();
    }

    /// <summary>
    /// Sends a command to the device that plays. It doesn't know an id made up here (<see cref="QueueItemDto.IsCopy"/>): a
    /// command about that entry, or that moves another one behind it, is logged and not sent.
    /// </summary>
    private async Task SendToPlayer(PlaybackCommandDto c)
    {
        var copies = (_queue?.Items ?? []).Where(i => i.IsCopy).Select(i => (Guid?)i.ItemId).ToHashSet();
        var known = c.ItemIds?.Where(id => !copies.Contains(id)).ToList();
        if (copies.Contains(c.ItemId) || copies.Contains(c.AfterItemId) || known?.Count < c.ItemIds?.Count)
        {
            Console.Error.WriteLine($"[PlayOn] {c.Kind}: a queue entry has an id that is there twice, and the other device doesn't know this one");
            // Remove still removes the others.
            if (known is not { Count: > 0 }) return;
            c = c with { ItemIds = known };
        }
        await Send(() => _hub.Command(c));
    }

    /// <summary>Shows the server's state in the player, with the position brought up to now.</summary>
    private void MirrorNow(bool? playing = null)
    {
        if (_state is not { } state) return;
        if (_queue is { } queue && queue.QueueRevision != _itemsRevision)
        {
            _items = queue.Items.Where(i => i.Track is not null)
                .Select(i => new QueueItem(i.Track!, null, i.Auto, i.PlaylistId, i.SeedTrackId) { Id = i.ItemId }).ToList();
            _itemsRevision = queue.QueueRevision;
        }
        var items = _items.ToList();
        var index = items.FindIndex(i => i.Id == state.CurrentItemId);
        if (state.Interlude is { Track: { } t } interlude)
        {
            index = Math.Min(index + 1, items.Count);
            items.Insert(index, new QueueItem(t, null, Auto: true, Seed: interlude.SeedTrackId) { Id = interlude.ItemId });
        }
        _player.Mirror(new PlayerState(items, index >= 0 ? index : null, playing ?? state.IsPlaying, PositionNow(), state.Shuffle,
            state.UnshuffledOrder, Player.FromHub(state.Repeat), state.Autoplay, state.Volume * 100, Player.FromHub(state.Context)));
    }

    private double PositionNow()
    {
        if (_state is not { IsPlaying: true }) return _anchor;
        return _anchor + Stopwatch.GetElapsedTime(_anchorAt).TotalSeconds;
    }

    /// <summary>Moves the seek bar on while another device plays (4 times a second).</summary>
    private void Tick() => MoveSeekBar().Forget();

    private async Task MoveSeekBar()
    {
        while (_player.Remote is not null && !_stop.IsCancellationRequested)
        {
            if (_state is { IsPlaying: true } && _player.Duration > 0) _player.Position = Math.Min(PositionNow(), _player.Duration);
            try { await Task.Delay(250, _stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    // MARK: Being the player

    /// <summary>
    /// The transfer this computer is playing for until the server makes it the active player: every report carries it,
    /// so a report for a transfer that already failed (this computer woke up late) is refused and the server says Stop.
    /// </summary>
    private Guid? _transferId;

    /// <summary>Transfers the server has failed: their TakeOver, if it comes late, is dropped.</summary>
    private readonly HashSet<Guid> _failedTransfers = [];

    public void TakeOver(TakeOverDto message) => FromHub(message, () =>
    {
        var takeOver = message with { Queue = HubMessages.Read(message.Queue), State = HubMessages.Read(message.State) };
        if (takeOver.TransferId != default && _failedTransfers.Contains(takeOver.TransferId))
        {
            Console.Error.WriteLine($"[PlayOn] TakeOver for failed transfer {takeOver.TransferId.ToString()[..8]}: dropped");
            return;
        }
        _transferId = takeOver.TransferId == default ? null : takeOver.TransferId;
        Log($"TakeOver play={takeOver.Play} q{takeOver.Queue.QueueRevision} transfer={_transferId?.ToString()[..8]}");
        _queue = takeOver.Queue;
        _state = takeOver.State;
        _revision = Math.Max(_revision, takeOver.State.Revision);
        _anchor = takeOver.State.PositionMs / 1000.0;
        _anchorAt = Stopwatch.GetTimestamp();
        _itemsRevision = -1;
        _player.Remote = null;
        MirrorNowInto(out var state);
        _player.Resume(state with { Playing = takeOver.Play });
        Connecting = null;
        PlayingOn = null;
        DismissBanner?.Invoke();
        _queueDirty = true;
        Report().Forget();
    });

    private void MirrorNowInto(out PlayerState state)
    {
        var s = _state!;
        _items = (_queue?.Items ?? []).Where(i => i.Track is not null)
            .Select(i => new QueueItem(i.Track!, null, i.Auto, i.PlaylistId, i.SeedTrackId) { Id = i.ItemId }).ToList();
        _itemsRevision = _queue?.QueueRevision ?? -1;
        var items = _items.ToList();
        var index = items.FindIndex(i => i.Id == s.CurrentItemId);
        if (s.Interlude is { Track: { } t } interlude)
        {
            index = Math.Min(index + 1, items.Count);
            items.Insert(index, new QueueItem(t, null, Auto: true, Seed: interlude.SeedTrackId) { Id = interlude.ItemId });
        }
        state = new PlayerState(items, index >= 0 ? index : null, s.IsPlaying, _anchor, s.Shuffle, s.UnshuffledOrder,
            Player.FromHub(s.Repeat), s.Autoplay, s.Volume * 100, Player.FromHub(s.Context));
    }

    public void Stop() => FromHub(nameof(Stop), () =>
    {
        Log("Stop");
        _transferId = null;
        EnterRemote();
        if (_state?.ActiveDeviceId is { } active && active != ThisDevice)
            PlayingOn = Devices.FirstOrDefault(d => d.Id == active) ?? PlayingOn;
        MirrorNow();
    });

    public void ExecuteCommand(PlaybackCommandDto message) => FromHub(message, () =>
    {
        var c = HubMessages.Read(message);
        Log($"command {c.Kind} (remote={_player.Remote is not null})");
        if (_player.Remote is not null) return;
        switch (c.Kind)
        {
            case PlaybackCommandKind.Play: _player.SetPaused(false); break;
            case PlaybackCommandKind.Pause: _player.SetPaused(true); break;
            case PlaybackCommandKind.Next: _player.Next(); break;
            case PlaybackCommandKind.Previous: _player.Previous(); break;
            case PlaybackCommandKind.Seek: _player.Seek(Math.Max(0, c.PositionMs ?? 0) / 1000.0); break;
            case PlaybackCommandKind.JumpTo when c.ItemId is { } id: _player.JumpTo(id); break;
            case PlaybackCommandKind.Remove when c.ItemIds is { } ids: _player.Remove(ids.ToHashSet()); break;
            case PlaybackCommandKind.Move when c.ItemId is { } id: _player.MoveItem(id, c.AfterItemId); break;
            case PlaybackCommandKind.SetShuffle when c.On is { } on: _player.Shuffle = on; break;
            case PlaybackCommandKind.SetAutoplay when c.On is { } on: _player.Autoplay = on; break;
            case PlaybackCommandKind.SetRepeat when c.Repeat is { } mode: _player.Repeat = Player.FromHub(mode); break;
            case PlaybackCommandKind.SetVolume when c.Volume is { } v: _player.Volume = Math.Clamp(v, 0, 1) * 100; break;
            case PlaybackCommandKind.PlayTracks:
                if (Tracks(c) is { Count: > 0 } all)
                {
                    // StartIndex counts in TrackIds; skip the ids the server didn't find. A track can be there twice.
                    var known = all.Select(t => t.Id).ToHashSet();
                    var start = c.StartIndex is { } si && si >= 0 && si < (c.TrackIds?.Count ?? 0) && known.Contains(c.TrackIds![si])
                        ? c.TrackIds.Take(si).Count(known.Contains)
                        : 0;
                    var playlist = c.Context is { Kind: HubContextKind.Playlist, Id: { } pl } ? pl : (Guid?)null;
                    var items = all.Select(t => new QueueItem(t, null, Playlist: playlist)).ToList();
                    _player.Play(items, start, Player.FromHub(c.Context));
                }
                break;
            case PlaybackCommandKind.PlayNext:
                _player.PlayNext(Tracks(c).Select(t => new QueueItem(t, null)).ToList());
                break;
            case PlaybackCommandKind.AddToQueue:
                _player.Enqueue(Tracks(c).Select(t => new QueueItem(t, null)).ToList());
                break;
            case PlaybackCommandKind.PlayInterlude when Tracks(c) is [var track, ..]:
                _player.PlayRecommendation(track, null);
                break;
        }
    });

    /// <summary>The command's tracks, as the server filled them in. Missing ones are reported (NotFound).
    /// The same track can be in TrackIds more than once (a playlist that repeats a song), and then in Tracks too.</summary>
    private IReadOnlyList<SimpleTrackDto> Tracks(PlaybackCommandDto c)
    {
        var ids = c.TrackIds ?? [];
        var found = (c.Tracks ?? []).DistinctBy(t => t.Id).ToDictionary(t => t.Id);
        var tracks = ids.Where(found.ContainsKey).Select(id => found[id]).ToList();
        if (ids.Count > 0 && tracks.Count == 0)
            Send(() => _hub.ReportProblem(new PlaybackProblemDto(ThisDevice, null, PlaybackProblemReason.NotFound, null))).Forget();
        else
            foreach (var missing in ids.Where(id => !found.ContainsKey(id)))
                Send(() => _hub.ReportProblem(new PlaybackProblemDto(ThisDevice, missing, PlaybackProblemReason.NotFound, null))).Forget();
        return tracks;
    }

    /// <summary>The player changed here: report it (once per burst of changes), when this computer is the player.</summary>
    private void LocalChanged()
    {
        if (_player.Remote is not null || _player.Mirroring || !Connected || _reportPending) return;
        if (!_player.Paused) DismissBanner?.Invoke();
        _reportPending = true;
        Later().Forget();
        return;

        async Task Later()
        {
            await Task.Delay(100);
            OnUi(() =>
            {
                _reportPending = false;
                Report().Forget();
            });
        }
    }

    private bool _heartbeat;

    private async Task Report()
    {
        if (_player.Remote is not null || !Connected) return;
        if (_queueDirty)
        {
            _queueDirty = false;
            var items = _player.Queue.Select(q => new QueueItemReportDto(q.Id, q.Track.Id, q.Auto, q.Playlist, q.Seed)).ToList();
            await Send(() => _hub.ReportQueue(items));
        }
        var p = _player;
        var playing = p.Playing && !p.Starting;
        Log($"report playing={playing} starting={p.Starting} item={p.Current?.Id.ToString()[..4]}");
        // Until libmpv actually plays (Starting), say paused: mirrors extrapolate from this report's time.
        var report = new PlaybackStateReportDto(p.Current?.Id, null, playing, (int)(p.Position * 1000), p.Shuffle,
            p.UnshuffledOrder, Player.Hub(p.Repeat), p.Autoplay, p.Volume / 100, Player.Hub(p.Context), _transferId);
        await Send(() => _hub.ReportState(report));
        if (playing && !_heartbeat) Beat().Forget();
    }

    /// <summary>Every ~10 s while playing here, so remotes' seek bars stay in step.</summary>
    private async Task Beat()
    {
        _heartbeat = true;
        try
        {
            while (!_stop.IsCancellationRequested && _player.Remote is null && _player.Playing && Connected)
            {
                await Task.Delay(Heartbeat, _stop.Token);
                if (_player.Remote is null && _player.Playing) await Report();
            }
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            _heartbeat = false;
        }
    }

    // MARK: Play on

    /// <summary>A device menu row was clicked: play there (Transfer), keeping play/pause as it is.</summary>
    public async Task PlayOn(Guid deviceId)
    {
        if (deviceId == ThisDevice && PlayingOn is null)
        {
            DismissBanner?.Invoke();
            if (_player.Current is not null && _player.Paused && _state?.ActiveDeviceId is null) _player.SetPaused(false);
            return;
        }
        await PlayOn(deviceId, PlayingOn is not null ? _state?.IsPlaying ?? false : _player.Playing);
    }

    private async Task PlayOn(Guid deviceId, bool playing)
    {
        Connecting = deviceId;
        var version = ++_connectingVersion;
        Expire().Forget();
        try
        {
            Console.Error.WriteLine($"[PlayOn] transfer to {deviceId.ToString()[..8]} play={playing}");
            await _hub.Transfer(deviceId, playing);
            Console.Error.WriteLine($"[PlayOn] transfer to {deviceId.ToString()[..8]} sent");
        }
        catch (Exception e)
        {
            // Also a cancelled call: the connection closed.
            Guard.Log($"play on {deviceId.ToString()[..8]}", e);
            OnUi(() => Failed(deviceId, TransferFailureReason.Declined));
        }
        return;

        async Task Expire()
        {
            await Task.Delay(ConnectingFor);
            OnUi(() =>
            {
                if (version != _connectingVersion || Connecting != deviceId) return;
                if (_resuming?.Id == deviceId) Failed(deviceId, TransferFailureReason.Timeout);
                Connecting = null;
            });
        }
    }

    public void TransferFailed(TransferFailedDto failure) => FromHub(failure, () =>
    {
        Console.Error.WriteLine($"[PlayOn] transfer to {failure.DeviceId.ToString()[..8]} failed: {failure.Reason}");
        if (failure.TransferId != default) _failedTransfers.Add(failure.TransferId);
        Failed(failure.DeviceId, failure.Reason);
    });

    private void Failed(Guid deviceId, TransferFailureReason reason)
    {
        // Only the device that asked hears about it.
        if (Connecting != deviceId) return;
        Connecting = null;
        var resuming = _resuming;
        _resuming = null;
        if (resuming?.Id == deviceId)
        {
            Stopped(resuming);
            return;
        }
        var device = Devices.FirstOrDefault(d => d.Id == deviceId);
        var name = device?.Name ?? "that device";
        // "Click in the Coral tab" is for browsers only; otherwise the music stayed where it was.
        var detail = reason switch
        {
            TransferFailureReason.Timeout => "It didn’t respond. Check that Coral is open there.",
            TransferFailureReason.NeedsUserGesture when device?.Kind is PlaybackDeviceKind.Web => "Click in the Coral tab there, then try again.",
            // Nothing loaded anywhere (a pick from the can't-play banner, a cold Play on): no music stayed anywhere, so the title only. Paused
            // with a queue here, the music did stay here.
            _ when PlayingOn is null && _player.Current is null => "",
            _ => $"The music stayed on {PlayingOn?.Name ?? "this computer"}.",
        };
        MenuClosing?.Invoke();
        Notify?.Invoke(new Banner(Glyph(device?.Kind ?? PlaybackDeviceKind.Web), $"Couldn’t play on {name}", detail));
    }

    public void Problem(PlaybackProblemDto problem) => FromHub(problem, () =>
    {
        if (problem.DeviceId == ThisDevice) return;
        var device = Devices.FirstOrDefault(d => d.Id == problem.DeviceId);
        var name = device?.Name ?? "that device";
        var glyph = Glyph(device?.Kind ?? PlaybackDeviceKind.Web);
        // A browser tab nobody has clicked: as a refused transfer, never "Nothing here is downloaded".
        if (problem.Reason == PlaybackProblemReason.NeedsUserGesture && device?.Kind is PlaybackDeviceKind.Web)
        {
            Notify?.Invoke(new Banner(glyph, $"Couldn’t play on {name}", "Click in the Coral tab there, then try again."));
            return;
        }
        // The whole request.
        if (problem.TrackId is null)
        {
            Notify?.Invoke(problem.Reason == PlaybackProblemReason.NotDownloaded
                ? new Banner(glyph, $"Nothing here is downloaded on {name}", "Download it there, then try again.")
                : new Banner(glyph, $"Couldn’t play this on {name}", ""));
            return;
        }
        // One track: name it. More from the same device within 10 s: one banner for all of them.
        if (_problemDevice == problem.DeviceId && _problemCount > 0)
        {
            if (_problemCount++ == 1) Notify?.Invoke(new Banner(glyph, $"Some tracks couldn’t play on {name}", ""));
            return;
        }
        _problemDevice = problem.DeviceId;
        _problemCount = 1;
        var version = ++_problemVersion;
        var title = TrackTitle(problem.TrackId.Value);
        Notify?.Invoke(new Banner(glyph,
            title is null ? $"A track couldn’t play on {name}" : $"“{title}” couldn’t play on {name}", "Skipped to the next track."));
        Expire().Forget();
        return;

        async Task Expire()
        {
            await Task.Delay(ProblemWindow);
            OnUi(() =>
            {
                if (version != _problemVersion) return;
                _problemCount = 0;
                _problemDevice = null;
            });
        }
    });

    private string? TrackTitle(Guid trackId) =>
        _queue?.Items.FirstOrDefault(i => i.TrackId == trackId)?.Track?.Title
        ?? (_state?.Interlude is { TrackId: var id, Track: { } t } && id == trackId ? t.Title : null)
        ?? _player.Queue.FirstOrDefault(q => q.Track.Id == trackId)?.Track.Title;

    // MARK: Helpers

    private static readonly bool Logging = Environment.GetEnvironmentVariable("CORAL_REMOTE_LOG") is { Length: > 0 };

    private void Log(string message)
    {
        if (Logging) Console.Error.WriteLine($"[Coral remote {ThisDevice.ToString()[..4]}] {message}");
    }

    public static string Glyph(PlaybackDeviceKind kind) => kind switch
    {
        PlaybackDeviceKind.Phone => Theme.Icons.DevicePhone,
        PlaybackDeviceKind.Tablet => Theme.Icons.DeviceTablet,
        PlaybackDeviceKind.Desktop => Theme.Icons.DeviceComputer,
        _ => Theme.Icons.DeviceBrowser,
    };

    private async Task SendAll(IReadOnlyList<PlaybackCommandDto> commands)
    {
        foreach (var c in commands) await Send(() => _hub.Command(c));
    }

    private async Task Send(Func<Task> call)
    {
        try
        {
            await call();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log("playback hub", e);
        }
    }

    /// <summary>Runs <paramref name="action"/> on the window's thread, where a failure must not end the app.</summary>
    private void OnUi(Action action)
    {
        if (_ui is null || SynchronizationContext.Current == _ui) Run();
        else _ui.Post(_ => Run(), null);

        void Run() => Guard.Attempt(action, "play on");
    }

    /// <summary>What this computer knows of the session, to put back when a message fails.</summary>
    private sealed record Session(PlaybackStateDto? State, PlaybackQueueDto? Queue, IReadOnlyList<QueueItem> Items, long ItemsRevision,
        long Revision, double Anchor, long AnchorAt, Guid? TransferId, PlayAfterTransfer? AfterTransfer);

    /// <summary>
    /// A message from the server or another device never ends the app, whatever is in it. One that fails is logged whole,
    /// what was known before it comes back, and the server is asked for the state again.
    /// </summary>
    private void FromHub(object? message, Action act) => OnUi(() =>
    {
        var before = new Session(_state, _queue, _items, _itemsRevision, _revision, _anchor, _anchorAt, _transferId, _afterTransfer);
        try
        {
            act();
        }
        catch (Exception e)
        {
            (_state, _queue, _items, _itemsRevision, _revision) = (before.State, before.Queue, before.Items, before.ItemsRevision, before.Revision);
            (_anchor, _anchorAt, _transferId, _afterTransfer) = (before.Anchor, before.AnchorAt, before.TransferId, before.AfterTransfer);
            Guard.Log($"a message from the playback hub, {message?.GetType().Name ?? "empty"} {JsonSerializer.Serialize(message)}", e);
            // Register logs an answer that fails too, and doesn't ask again.
            Register().Forget();
        }
    });

}

/// <summary>A row of the Play on menu (44px; the active one with ✓, and its volume when the player bar has none).</summary>
public sealed record DeviceRow(Guid Id, string Name, PlaybackDeviceKind Kind, bool IsActive, bool CantPlay, bool IsConnecting, bool HasVolume)
{
    public string Glyph => RemoteControl.Glyph(Kind);
    public bool ShowsCheck => IsActive && !IsConnecting;
    public bool ShowsVolume => IsActive && HasVolume;
    public string VolumeLabel => $"Volume on {Name}";
    /// <summary>This computer when its audio engine didn't load: .4 with "Can’t play", and not pickable.</summary>
    public bool IsEnabled => !CantPlay;
}
