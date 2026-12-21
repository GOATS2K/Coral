import Foundation
import os
import Observation

// Play on (docs/plans/remote-control-api.md, draft 4): connects this iPhone's Player to the user's other devices
// through the playback hub. Ported from the desktop app's RemoteControl, so both behave the same.
//
// While this iPhone plays, it reports its queue and state and runs the commands other devices send it. While another
// device plays, the Player is in remote mode: it shows that device's state, and its controls become commands.

extension UUID {
    /// How the hub writes Guids.
    var hub: String { uuidString.lowercased() }
}

extension Player.RepeatMode {
    var hub: HubRepeat {
        switch self { case .off: .Off; case .all: .All; case .one: .One }
    }
    init(_ hub: HubRepeat) {
        switch hub { case .Off: self = .off; case .All: self = .all; case .One: self = .one }
    }
}

extension Player {
    /// "Playing from …" for the hub. Pages this app has no hub kind for go as Other with their name; a radio as Other
    /// with its seed track id.
    static func hubContext(_ c: PlaybackContext?, source: String, playlist: String?) -> HubContext? {
        if let c {
            switch c.kind {
            case .album: return HubContext(kind: .Album, id: c.id)
            case .playlist: return HubContext(kind: .Playlist, id: c.id)
            case .artist: return HubContext(kind: .Artist, id: c.id)
            // The hub has no Radio kind: a radio goes as Other with its seed track, no name (as web and desktop).
            case .radio: return HubContext(kind: .Other, id: c.id)
            }
        }
        if let playlist { return HubContext(kind: .Playlist, id: playlist) }
        return source.isEmpty ? HubContext(kind: .None) : HubContext(kind: .Other, name: source)
    }

    /// The page another device's queue came from, where this app has one (its Play turns into Pause).
    static func context(_ c: HubContext?) -> PlaybackContext? {
        guard let c, let id = c.id else { return nil }
        switch c.kind {
        case .Album: return .album(id)
        case .Playlist: return .playlist(id)
        case .Artist: return .artist(id)
        default: return nil
        }
    }
}

/// A Play on banner (transfer failed, went offline, the one-track problem): the device's glyph, a title and a
/// line, and optionally an accent pill. Sticky ones stay until something plays.
struct RemoteBanner: Identifiable, Equatable {
    let id = UUID()
    let kind: HubDeviceKind
    let title: String
    var detail: String?
    var action: String?
    var sticky = false
    /// For went offline: the device that dropped, so its coming back clears the banner.
    var deviceId: String?
}

@MainActor @Observable
final class RemoteControl {
    /// The user's devices, as the hub lists them.
    private(set) var devices: [PlaybackDevice] = []
    /// The other device playing now; nil while this iPhone plays or nothing does.
    private(set) var playingOn: PlaybackDevice? {
        didSet {
            // Another device or none: a held volume and the volume panel were for the one before.
            guard playingOn?.id != oldValue?.id else { return }
            volumeHold.end(volumeHold.generation)
            volumePanelShown = false
        }
    }
    /// The device a transfer is waiting on, for up to 10 s.
    private(set) var connecting: String?
    private(set) var connected = false
    var banner: RemoteBanner?
    /// The volume of the device playing elsewhere (0–1), when it has one.
    var volume: Double? { playingOn?.supportsVolume == true ? state?.volume : nil }
    /// #306's hold, the one for this iPhone: a volume button press, the volume panel's slider and Play on's row all
    /// hold here, so they always show the same value.
    private(set) var volumeHold = VolumeHold()
    /// The volume to show: the held one while a change from here waits for its report, else the reported one.
    var shownVolume: Double? { volume.map { volumeHold.value ?? $0 } }
    /// The volume panel shows (a volume button was pressed).
    private(set) var volumePanelShown = false
    @ObservationIgnored var holdDuration = VolumeHold.duration
    @ObservationIgnored var panelDuration: Duration = .seconds(2)
    /// Waits for the hold and the panel (real time in the app, a fake in the tests).
    @ObservationIgnored var volumeTimer: VolumeTimer = VolumeTimers.real
    @ObservationIgnored private var panelVersion = 0
    /// What keeps the volume panel up: a finger on it, VoiceOver on its slider.
    enum PanelHold: Hashable { case touch, voiceOver }
    @ObservationIgnored private var panelHolds: Set<PanelHold> = []
    /// Tests: sees each command in place of the hub.
    @ObservationIgnored var commandSent: ((HubCommand) -> Void)?

    @ObservationIgnored private(set) var thisDevice = ""
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private let player: Player
    @ObservationIgnored private var hub: PlaybackHub?
    private var state: HubState?
    @ObservationIgnored private var queue: HubQueue?
    @ObservationIgnored private var revision: Int64 = -1
    @ObservationIgnored private var anchor: Double = 0
    @ObservationIgnored private var anchorAt = Date()
    @ObservationIgnored private var queueDirty = true
    @ObservationIgnored private var reportPending = false
    @ObservationIgnored private var heartbeat: Task<Void, Never>?
    @ObservationIgnored private var ticking: Task<Void, Never>?
    @ObservationIgnored private var connectingVersion = 0
    /// The device this iPhone last asked to play, so its TransferFailed (sent a moment after the 10 s spinner
    /// ends) still finds who asked.
    @ObservationIgnored private var asked: String?
    /// The TakeOver this iPhone is playing for, until the server reports it active (echoed as transferId).
    @ObservationIgnored private var transfer: String?
    /// Counts failed transfers; Now playing closes Play on when it changes (a failed transfer shows the menu closed).
    private(set) var transferFailures = 0
    @ObservationIgnored private var problemDevice: String?
    @ObservationIgnored private var problemCount = 0
    @ObservationIgnored private var problemVersion = 0
    /// When the other device paused, in this iPhone's clock: the silence stays 5 minutes after it (task 374).
    @ObservationIgnored private(set) var remotePausedAt: Date?
    @ObservationIgnored private var silenceVersion = 0
    /// This iPhone's clock (tests set it).
    @ObservationIgnored var now: () -> Date = Date.init
    /// Lock screen and in-app commands that came while the hub was down (the app was woken from a suspension). Sent
    /// after the hub is back if they are under `commandWait` old.
    @ObservationIgnored private var waiting: [(command: HubCommand, at: Date)] = []
    static let commandWait: TimeInterval = 10
    /// Task 374's lines: waiting commands and the silence across a hub drop.
    nonisolated static let log = Logger(subsystem: "app.coral.ios", category: "play-on")
    /// When the hub dropped while another device played (nil: it did not, or it is back). The silence stays for
    /// `SilentSessionRule.reconnectLimit` after it.
    @ObservationIgnored private(set) var droppedAt: Date?

    init(player: Player) {
        self.player = player
        player.changed = { [weak self] queue in self?.localChanged(queue: queue) }
        player.couldNotPlay = { [weak self] track in self?.report(problem: track) }
        player.silence.changed = { [weak self] in self?.updateSilence() }
    }

    // MARK: Connection

    /// Signed in: connect to the playback hub as this device and stay connected.
    func connect(api: CoralAPI) {
        disconnect()
        let hub = PlaybackHub { [weak self] in
            guard let api = self?.app?.api, let self else { return nil }
            // Which device this session is, from the server (a stored id can be from another sign-in). Being a
            // request, it also refreshes a lapsed access token before the WebSocket carries it.
            guard await self.findThisDevice(api) else { return nil }
            return api.hubURL()
        }
        hub.onMessage = { [weak self] target, args in self?.receive(target, args) }
        hub.onConnected = { [weak self] in Task { await self?.register() } }
        hub.onDisconnected = { [weak self] in self?.disconnected() }
        self.hub = hub
        hub.start()
    }

    /// Signed out: leave the hub; this iPhone plays on its own.
    func disconnect() {
        let wasRemote = player.isRemote
        hub?.stop()
        hub = nil
        disconnected()
        waiting = []
        // Signed out: no reconnect is coming, so the silence ends now, and the other device's track leaves the lock
        // screen too.
        droppedAt = nil
        updateSilence()
        if wasRemote { player.clearNowPlaying() }
        devices = []
        state = nil
        queue = nil
        revision = -1
        banner = nil
    }

    /// Back in the foreground: a suspended socket is gone, so reconnect now.
    func foreground() {
        hub?.nudge()
        // Back in Coral: an old interruption (a call, another app) no longer keeps the silence off.
        if !player.silence.otherAudioPlaying { player.silence.clearInterruption() }
    }

    /// The phone lost every network path (Airplane Mode): drop the hub now rather than after its ~45 s silence check.
    /// Back on a network: reconnect now rather than after the backoff.
    func networkChanged(available: Bool) { if available { hub?.nudge() } else { hub?.restart() } }

    /// This session's device. False when the server can't be reached.
    private func findThisDevice(_ api: CoralAPI) async -> Bool {
        guard let all = try? await api.run({ try await $0.getDevices().ok.body.json }) else { return false }
        if let me = all.first(where: \.isCurrent) { thisDevice = me.id.lowercased() }
        return true
    }

    private func register() async {
        guard let hub else { return }
        do {
            let data = try await hub.invoke("Register", true, false)
            let snapshot = try PlaybackHub.decoder.decode(HubSnapshot.self, from: data)
            connected = true
            app?.hubConnected = true
            devices = snapshot.devices
            revision = -1
            let s = snapshot.state
            queueChanged(snapshot.queue)
            droppedAt = nil
            stateChanged(s)
            sendWaiting()
            updateSilence()
            // Still playing here: tell everyone.
            queueDirty = true
            if !player.isRemote, !player.paused { localChanged(queue: true) }
        } catch {
            console("playback hub register: \(error)")
        }
    }

    private func disconnected() {
        connected = false
        app?.hubConnected = false
        connecting = nil
        // A drop while another device played: the silence stays a while so a locked iPhone is still running when the
        // hub is back.
        if player.isRemote { droppedAt = now() }
        // Can't reach the player any more: stop sending into the void and show it paused here.
        if player.isRemote {
            player.remote = nil
            mirrorNow(playing: false)
        }
        ticking?.cancel()
        heartbeat?.cancel()
        playingOn = nil
        updateSilence()
    }

    private func receive(_ target: String, _ args: [Data]) {
        func arg<T: Decodable>(_ type: T.Type) -> T? {
            guard let first = args.first else { return nil }
            do { return try PlaybackHub.decoder.decode(T.self, from: first) } catch {
                console("playback hub \(target): \(error)")
                return nil
            }
        }
        console("playback hub ← \(target)")
        switch target {
        case "DevicesChanged": if let d = arg([PlaybackDevice].self) { devicesChanged(d) }
        case "StateChanged": if let s = arg(HubState.self) { stateChanged(s) }
        case "QueueChanged": if let q = arg(HubQueue.self) { queueChanged(q) }
        case "ExecuteCommand": if let c = arg(HubCommand.self) { execute(c) }
        case "TakeOver": if let t = arg(HubTakeOver.self) { takeOver(t) }
        case "Stop": stop()
        case "TransferFailed":
            if let f = arg(HubTransferFailed.self) {
                // This iPhone's own TakeOver failed (timed out before it started): drop it.
                if let id = f.transferId, id == transfer { transfer = nil; stop() } else { failed(f.deviceId, f.reason) }
            }
        case "Problem": if let p = arg(HubProblem.self) { problem(p) }
        default: break
        }
    }

    // MARK: State from the server

    func devicesChanged(_ list: [PlaybackDevice]) {
        devices = list
        if let target = asked, list.contains(where: { $0.id == target && $0.isActive }) { connecting = nil; asked = nil }
        if let on = playingOn { playingOn = list.first { $0.id == on.id } ?? on }
        // Went offline stays until Play here, a swipe, or the device coming back.
        if let b = banner, b.sticky, let id = b.deviceId, list.contains(where: { $0.id == id && $0.isOnline }) { banner = nil }
    }

    func queueChanged(_ q: HubQueue) {
        if let have = queue, q.queueRevision < have.queueRevision { return }
        queue = q
        if player.isRemote { mirrorNow() }
    }

    func stateChanged(_ s: HubState) {
        guard s.revision > revision else { return }
        revision = s.revision
        state = s
        if s.isPlaying { remotePausedAt = nil } else if remotePausedAt == nil {
            remotePausedAt = s.updatedAt.addingTimeInterval(now().timeIntervalSince(s.serverTime))  // in this iPhone's clock
        }
        defer { updateSilence() }
        anchor = Double(s.positionMs) / 1000 + (s.isPlaying ? max(0, s.serverTime.timeIntervalSince(s.updatedAt)) : 0)
        anchorAt = Date()

        guard let active = s.activeDeviceId else {
            if player.isRemote, let gone = playingOn {
                // Went offline: the playing device dropped off (after the server's 20 s grace).
                player.remote = nil
                mirrorNow(playing: false)
                banner = RemoteBanner(kind: gone.kind, title: "\(gone.name) went offline", detail: "Continue here from where it stopped.",
                                      action: "Play here", sticky: true, deviceId: gone.id)
            }
            playingOn = nil
            return
        }
        if active == thisDevice {
            transfer = nil
            playingOn = nil
            return
        }
        if banner?.sticky == true { banner = nil }
        // Playing here and someone else is reported active. If the music was started here after their last report,
        // this iPhone's own report is on its way and the server will Stop them. If not, this iPhone missed their
        // take-over (a launch, a network drop, a suspended socket): stop here and mirror them, rather than reporting
        // and stopping them.
        if !player.isRemote, !player.paused, playingOn == nil {
            let theirs = s.updatedAt.addingTimeInterval(Date().timeIntervalSince(s.serverTime))  // in this iPhone's clock
            if (player.playedAt ?? .distantPast) > theirs { return }
            console("playback hub: \(active) took over while this iPhone wasn't listening; stopping here")
            player.halt()
        }
        enterRemote()
        playingOn = devices.first { $0.id == active }
            ?? PlaybackDevice(id: active, name: "Another device", kind: .Web, isOnline: true, isActive: true, canPlay: true,
                              supportsVolume: false, lastActiveAt: nil)
        mirrorNow()
    }

    private func enterRemote() {
        guard !player.isRemote else { return }
        player.remote = { [weak self] c in self?.send(c) }
        player.halt()
        ticking?.cancel()
        ticking = Task { [weak self] in
            while !Task.isCancelled {
                guard let self, self.player.isRemote else { return }
                if self.state?.isPlaying == true { self.player.tick(position: self.positionNow()) }
                try? await Task.sleep(for: .milliseconds(250))
            }
        }
    }

    /// `since`: when the command first had to wait (it keeps that time through every retry).
    private func send(_ c: HubCommand, since: Date? = nil) {
        if let commandSent { commandSent(c); return }
        guard let hub else { return }
        // Just woken from a suspension (a lock screen tap): the socket may be gone. Reconnect, then send.
        guard hub.fresh else { return wait(c, since: since) }
        Task {
            do { try await hub.invoke("Command", c) } catch {
                console("playback hub command \(c.kind): \(error)")
                // Only a command that never reached the hub waits. One the hub refused stays refused.
                if Self.lostConnection(error) { wait(c, since: since) }
            }
        }
    }

    /// The call never reached the hub: the connection was down or dropped, or the socket could not send.
    static func lostConnection(_ error: any Error) -> Bool {
        guard let e = error as? HubError else { return true }
        return e.lostConnection
    }

    private func wait(_ c: HubCommand, since: Date? = nil) {
        let at = since ?? now()
        guard now().timeIntervalSince(at) < Self.commandWait else {
            return Self.log.info("dropped waiting \(c.kind.rawValue, privacy: .public)")
        }
        Self.log.info("\(c.kind.rawValue, privacy: .public) waits for the hub")
        let first = waiting.isEmpty
        waiting.append((c, at))
        // One reconnect for a burst of commands.
        guard first, let hub else { return }
        if hub.connected { hub.restart() } else { hub.nudge() }
    }

    /// Back on the hub: sends what waited, unless it is too old or this iPhone plays now.
    private func sendWaiting() {
        let due = waiting
        waiting = []
        for w in due {
            guard now().timeIntervalSince(w.at) < Self.commandWait, player.isRemote else {
                Self.log.info("dropped waiting \(w.command.kind.rawValue, privacy: .public)")
                continue
            }
            send(w.command, since: w.at)
        }
    }

    // MARK: Silence (task 374)

    #if DEBUG
    /// Tests: the hub connection dropped (a network switch, a missed keep-alive).
    func hubDroppedForTesting() { disconnected() }
    #endif

    /// Holds the silent session while another device plays, and for 5 minutes after it paused.
    func updateSilence() {
        let silence = player.silence
        let remote = player.isRemote && playingOn != nil
        let reconnecting = droppedAt.map { now().timeIntervalSince($0) < SilentSessionRule.reconnectLimit } ?? false
        // Remote mode is over (and no reconnect is awaited): a later remote session starts its own pause clock, and an
        // interruption no longer counts. During the minute after a hub drop, both stay.
        if !remote, !reconnecting {
            remotePausedAt = nil
            silence.clearInterruption()
        }
        let playing = state?.isPlaying == true
        let hold = SilentSessionRule.shouldHold(remote: remote, playing: playing, pausedAt: remotePausedAt,
                                                holding: silence.holding, otherAudio: silence.otherAudioPlaying,
                                                interrupted: silence.interrupted, reconnecting: reconnecting, now: now())
        silence.set(hold)
        // Holding while paused or while the hub is away: look again when that time is over.
        silenceVersion += 1
        let until: Date? = if !hold { nil }
            else if !remote { droppedAt.map { $0.addingTimeInterval(SilentSessionRule.reconnectLimit) } }
            else if !playing { remotePausedAt.map { $0.addingTimeInterval(SilentSessionRule.pauseLimit) } }
            else { nil }
        guard let until else { return }
        let version = silenceVersion
        let wait = until.timeIntervalSince(now())
        Task { [weak self] in
            try? await Task.sleep(for: .seconds(max(0, wait) + 0.5))
            guard let self, version == self.silenceVersion else { return }
            self.updateSilence()
        }
    }

    private func mirrored() -> Player.Mirrored? {
        guard let s = state else { return nil }
        var items = (queue?.items ?? []).compactMap(item)
        var index = items.firstIndex { $0.id.hub == s.currentItemId }
        if let interlude = s.interlude, let it = item(interlude) {
            let at = min((index ?? -1) + 1, items.count)
            items.insert(it, at: at)
            index = at
        }
        return Player.Mirrored(items: items, index: index, playing: s.isPlaying, position: positionNow(), shuffle: s.shuffle,
                               unshuffled: (s.unshuffledOrder ?? []).compactMap(UUID.init(uuidString:)),
                               repeatMode: .init(s.repeat), autoplay: s.autoplay, context: Player.context(s.context),
                               source: s.context?.name ?? "", device: playingOn?.name)
    }

    private func item(_ i: HubItem) -> QueueItem? {
        guard let t = i.track else { return nil }
        var q = QueueItem(track: t, artwork: app?.artwork(t.album.id), auto: i.auto, playlist: i.playlistId, seedTrackId: i.seedTrackId)
        q.id = UUID(uuidString: i.itemId) ?? UUID()
        return q
    }

    /// Shows the server's state in the player, with the position brought up to now.
    private func mirrorNow(playing: Bool? = nil) {
        guard var m = mirrored() else { return }
        if let playing { m.playing = playing }
        player.mirror(m)
    }

    private func positionNow() -> Double {
        guard state?.isPlaying == true else { return anchor }
        return anchor + Date().timeIntervalSince(anchorAt)
    }

    // MARK: Being the player

    private func takeOver(_ t: HubTakeOver) {
        // Echoed on reports until the server makes this iPhone the player (transfer-timeout).
        transfer = t.transferId.flatMap { $0 == "00000000-0000-0000-0000-000000000000" ? nil : $0 }
        queue = t.queue
        state = t.state
        revision = max(revision, t.state.revision)
        anchor = Double(t.state.positionMs) / 1000
            + (t.state.isPlaying ? max(0, t.state.serverTime.timeIntervalSince(t.state.updatedAt)) : 0)
        anchorAt = Date()
        guard var m = mirrored() else { return }
        m.playing = t.play
        ticking?.cancel()
        player.resume(m)
        connecting = nil
        playingOn = nil
        if banner?.sticky == true { banner = nil }
        queueDirty = true
        updateSilence()
        Task { await report() }
    }

    private func stop() {
        transfer = nil
        enterRemote()
        if let active = state?.activeDeviceId, active != thisDevice {
            playingOn = devices.first { $0.id == active } ?? playingOn
        }
        mirrorNow()
        updateSilence()
    }

    private func execute(_ c: HubCommand) {
        console("playback hub command \(c.kind) (remote \(player.isRemote))")
        guard !player.isRemote else { return }
        switch c.kind {
        case .Play: player.setPaused(false)
        case .Pause: player.setPaused(true)
        case .Next: player.next()
        case .Previous: player.previous()
        case .Seek: player.seek(to: Double(c.positionMs ?? 0) / 1000)
        case .JumpTo: if let id = c.itemId.flatMap(UUID.init(uuidString:)) { player.jump(toItem: id) }
        case .Remove: player.removeItems(Set((c.itemIds ?? []).compactMap(UUID.init(uuidString:))))
        case .Move:
            if let id = c.itemId.flatMap(UUID.init(uuidString:)) { player.moveItem(id, after: c.afterItemId.flatMap(UUID.init(uuidString:))) }
        case .SetShuffle: if let on = c.on { player.shuffle = on }
        case .SetAutoplay: if let on = c.on { player.autoplay = on }
        case .SetRepeat: if let r = c.repeat { player.repeatMode = .init(r) }
        case .SetVolume: break // iOS apps can't set the system volume (supportsVolume: false)
        case .PlayTracks:
            let all = tracks(c)
            guard !all.isEmpty else { return }
            let ids = c.trackIds ?? []
            let startId = c.startIndex.flatMap { ids.indices.contains($0) ? ids[$0] : nil }
            let start = startId.flatMap { s in all.firstIndex { $0.id == s } } ?? 0
            let playlist = c.context?.kind == .Playlist ? c.context?.id : nil
            let items = all.map { QueueItem(track: $0, artwork: app?.artwork($0.album.id), playlist: playlist) }
            player.play(items, at: start, from: c.context?.name ?? "", context: Player.context(c.context))
        case .PlayNext:
            for t in tracks(c).reversed() { player.playNext(t) }
        case .AddToQueue:
            for t in tracks(c) { player.enqueue(t) }
        case .PlayInterlude:
            if let t = tracks(c).first { player.playRecommendation(t) }
        }
    }

    /// The command's tracks as the server filled them in. Missing ones are reported (NotFound).
    private func tracks(_ c: HubCommand) -> [Track] {
        let ids = c.trackIds ?? []
        let found = Dictionary((c.tracks ?? []).map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        let tracks = ids.compactMap { found[$0] }
        if !ids.isEmpty, tracks.isEmpty {
            send(problem: HubProblem(deviceId: thisDevice, trackId: nil, reason: .NotFound, message: nil))
        } else {
            for missing in ids where found[missing] == nil {
                send(problem: HubProblem(deviceId: thisDevice, trackId: missing, reason: .NotFound, message: nil))
            }
        }
        return tracks
    }

    private func report(problem track: Track) {
        guard connected, !player.isRemote else { return }
        send(problem: HubProblem(deviceId: thisDevice, trackId: track.id, reason: .Other, message: nil))
    }

    private func send(problem: HubProblem) {
        guard let hub else { return }
        Task { try? await hub.invoke("ReportProblem", problem) }
    }

    /// The player changed here: report it (once per burst of changes) while this iPhone is the player.
    private func localChanged(queue changedQueue: Bool) {
        if changedQueue { queueDirty = true }
        guard !player.isRemote, !player.mirroring, connected, !reportPending else { return }
        if !player.paused, banner?.sticky == true { banner = nil }
        reportPending = true
        Task {
            try? await Task.sleep(for: .milliseconds(100))
            reportPending = false
            await report()
        }
    }

    private func report() async {
        guard !player.isRemote, connected, let hub else { return }
        // Just woken from a suspension: what's buffered may say another device took over. Wait for the hub to catch
        // up (or reconnect) instead of claiming the music with a stale report.
        guard hub.fresh else { return console("playback hub: not reporting, nothing heard for a while") }
        if queueDirty {
            queueDirty = false
            let items = player.queue.map(HubItemReport.init)
            do { try await hub.invoke("ReportQueue", items) } catch { console("playback hub ReportQueue: \(error)") }
        }
        let p = player
        // Not playing until the audio has started (Player.waiting), so other devices' clocks start with it.
        let r = HubStateReport(currentItemId: p.current?.id.hub, interlude: nil, isPlaying: !p.paused && !p.waiting, positionMs: Int(p.position * 1000),
                               shuffle: p.shuffle, unshuffledOrder: p.unshuffledOrder?.map(\.hub), repeat: p.repeatMode.hub,
                               autoplay: p.autoplay, volume: nil,
                               context: Player.hubContext(p.context, source: p.source, playlist: p.current?.playlist),
                               transferId: transfer)
        do { try await hub.invoke("ReportState", r) } catch { console("playback hub ReportState: \(error)") }
        if !p.paused, heartbeat == nil { beat() }
    }

    /// Every ~10 s while playing here, so other devices' seek bars stay in step.
    private func beat() {
        heartbeat = Task { [weak self] in
            defer { self?.heartbeat = nil }
            while !Task.isCancelled {
                try? await Task.sleep(for: .seconds(10))
                guard let self, !Task.isCancelled, !self.player.isRemote, !self.player.paused, self.connected else { return }
                await self.report()
            }
        }
    }

    // MARK: Play on

    struct Row: Identifiable, Equatable {
        let id: String
        let name: String
        let kind: HubDeviceKind
        let active: Bool
        let connecting: Bool
        let supportsVolume: Bool
    }

    /// The Play on sheet, online devices only: this iPhone, then the others that can play, the playing one
    /// first and the rest by when they were last used.
    var rows: [Row] {
        var rows = [Row(id: thisDevice, name: "This iPhone", kind: .Phone, active: playingOn == nil && connecting == nil,
                        connecting: connecting == thisDevice, supportsVolume: false)]
        let others = devices.filter { $0.id != thisDevice && $0.canPlay && $0.isOnline }
            .sorted { a, b in
                let (aa, bb) = (a.id == playingOn?.id, b.id == playingOn?.id)
                if aa != bb { return aa }
                return (a.lastActiveAt ?? .distantPast) > (b.lastActiveAt ?? .distantPast)
            }
        rows += others.map {
            Row(id: $0.id, name: $0.name, kind: $0.kind, active: $0.id == playingOn?.id && connecting == nil,
                connecting: connecting == $0.id, supportsVolume: $0.supportsVolume)
        }
        return rows
    }

    /// Nobody else to play on: the menu says how to get one.
    var noOtherDevices: Bool { rows.count == 1 }

    /// A menu row was tapped: play there (Transfer), keeping play or pause as it is.
    func playOn(_ deviceId: String) {
        if deviceId == thisDevice, playingOn == nil {
            if banner?.sticky == true { banner = nil }
            return
        }
        guard let hub, connected else { return }
        let playing = playingOn != nil ? state?.isPlaying ?? false : !player.paused
        connecting = deviceId
        asked = deviceId
        connectingVersion += 1
        let version = connectingVersion
        Task {
            try? await Task.sleep(for: .seconds(10))
            if version == connectingVersion, connecting == deviceId { connecting = nil }
            try? await Task.sleep(for: .seconds(10))
            if version == connectingVersion, asked == deviceId { asked = nil }
        }
        Task {
            do { try await hub.invoke("Transfer", deviceId, playing) } catch {
                console("playback hub Transfer: \(error)")
                failed(deviceId, .Declined)
            }
        }
    }

    /// Went offline's Play here: carry on here from where the other device stopped.
    func playHere() {
        banner = nil
        guard var m = mirrored() else { return player.setPaused(false) }
        m.playing = true
        m.position = anchor
        player.resume(m)
    }

    /// The volume row's slider (only shown for a device that has one).
    func setVolume(_ v: Double) {
        send(HubCommand(kind: .SetVolume, volume: min(1, max(0, v))))
    }

    /// A change from this iPhone (a press, a drag step, a VoiceOver step): holds it until 1 s after the last change,
    /// and sends it when `send` is true. Returns the change's generation.
    @discardableResult
    func changeVolume(_ v: Double, send: Bool = true) -> Int {
        let x = min(1, max(0, v))
        let generation = volumeHold.set(x)
        if send { setVolume(x) }
        volumeTimer(holdDuration) { [weak self] in self?.endVolumeHold(generation) }
        return generation
    }

    /// The wait after a change is over: the hold ends unless a later change came.
    func endVolumeHold(_ generation: Int) { volumeHold.end(generation) }

    /// A volume button press: the new volume, and the panel.
    func pressedVolume(to v: Double) {
        changeVolume(v)
        showVolumePanel()
    }

    /// Shows the volume panel, or keeps it: it goes 2 s after the last call.
    func showVolumePanel() {
        volumePanelShown = true
        panelVersion += 1
        let version = panelVersion
        volumeTimer(panelDuration) { [weak self] in
            guard let self, version == self.panelVersion, self.panelHolds.isEmpty else { return }
            self.volumePanelShown = false
        }
    }

    func hideVolumePanel() {
        panelVersion += 1
        volumePanelShown = false
    }

    /// A finger on the panel, or VoiceOver on its slider: the panel stays. When the last one leaves, the 2 s start
    /// again.
    func holdVolumePanel(_ hold: PanelHold, _ on: Bool) {
        if on { panelHolds.insert(hold) } else { panelHolds.remove(hold) }
        if !on, panelHolds.isEmpty, volumePanelShown { showVolumePanel() }
    }

    private func failed(_ deviceId: String, _ reason: HubTransferFailure) {
        // Only the device that asked hears about it.
        guard asked == deviceId else { return }
        asked = nil
        if connecting == deviceId { connecting = nil }
        let device = devices.first { $0.id == deviceId }
        // Nothing loaded anywhere: no "stayed on" line. Loaded means another
        // device is playing or paused, or this iPhone is the active player with a queue; a queue left here by a
        // device that went offline (no active device) doesn't count.
        let nothingPlaying = playingOn == nil && !(player.current != nil && state?.activeDeviceId == thisDevice)
        let detail: String? = switch reason {
        case .Timeout: "It didn’t respond. Check that Coral is open there."
        // A browser tab that hasn't been clicked yet can't start audio; other kinds don't need a click.
        case .NeedsUserGesture where device?.kind == .Web: "Click in the Coral tab there, then try again."
        // Names the device that was playing.
        default: nothingPlaying ? nil : "The music stayed on \(playingOn?.name ?? "this iPhone")."
        }
        transferFailures += 1
        banner = RemoteBanner(kind: device?.kind ?? .Web, title: "Couldn’t play on \(device?.name ?? "that device")", detail: detail)
    }

    private func problem(_ p: HubProblem) {
        guard p.deviceId != thisDevice else { return }
        let device = devices.first { $0.id == p.deviceId }
        let name = device?.name ?? "that device"
        let kind = device?.kind ?? .Web
        guard let trackId = p.trackId else {
            // Whole request: by reason.
            banner = switch p.reason {
            case .NotDownloaded: RemoteBanner(kind: kind, title: "Nothing here is downloaded on \(name)", detail: "Download it there, then try again.")
            case .NeedsUserGesture where kind == .Web: RemoteBanner(kind: kind, title: "Couldn’t play on \(name)", detail: "Click in the Coral tab there, then try again.")
            default: RemoteBanner(kind: kind, title: "Couldn’t play this on \(name)")
            }
            return
        }
        // One track: name it. More from the same device within 10 s: one banner for all of them.
        if problemDevice == p.deviceId, problemCount > 0 {
            problemCount += 1
            if problemCount == 2 { banner = RemoteBanner(kind: kind, title: "Some tracks couldn’t play on \(name)") }
            return
        }
        problemDevice = p.deviceId
        problemCount = 1
        problemVersion += 1
        let version = problemVersion
        let title = (queue?.items.first { $0.trackId == trackId }?.track?.title)
            ?? (state?.interlude?.trackId == trackId ? state?.interlude?.track?.title : nil)
            ?? player.queue.first { $0.track.id == trackId }?.track.title
        banner = RemoteBanner(kind: kind, title: title.map { "“\($0)” couldn’t play on \(name)" } ?? "A track couldn’t play on \(name)",
                              detail: "Skipped to the next track.")
        Task {
            try? await Task.sleep(for: .seconds(10))
            guard version == problemVersion else { return }
            problemCount = 0
            problemDevice = nil
        }
    }
}
