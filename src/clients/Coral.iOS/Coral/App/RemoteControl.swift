import Foundation
import os
import Observation

// Play on (docs/plans/remote-control-api.md, draft 4): connects this iPhone's Player to the user's other devices
// through the playback hub. Ported from the desktop app's RemoteControl, so both behave the same.
//
// While this iPhone plays, it reports its queue and state and runs the commands other devices send it. While another
// device plays, the Player is in remote mode: it shows that device's state, and its controls become commands.

/// A Play on banner (transfer failed, went offline, the one-track problem): the device's glyph, a title and a
/// line, and optionally an accent pill. Sticky ones stay until something plays.
struct RemoteBanner: Identifiable, Equatable {
    let id = UUID()
    let kind: HubDeviceKind
    let title: String
    var detail: String?
    var action: Action?
    var sticky = false
    /// For went offline: the device that dropped, so its coming back clears the banner.
    var deviceId: String?
    /// About the server, so with its symbol in place of the device's.
    var serverGone = false

    enum Action: String { case playHere = "Play here", resume = "Resume playback" }

    static func wentOffline(_ device: PlaybackDevice) -> RemoteBanner {
        RemoteBanner(kind: device.kind, title: "\(device.name) went offline", detail: "Continue here from where it stopped.",
                     action: .playHere, sticky: true, deviceId: device.id)
    }
}

/// Runs `action` on the main actor once `duration` has passed. The app waits in real time (`VolumeTimers.real`);
/// the tests pass a fake that runs the action when the test says so.
typealias VolumeTimer = @MainActor @Sendable (_ duration: Duration, _ action: @escaping @MainActor () -> Void) -> Void

enum VolumeTimers {
    static let real: VolumeTimer = { duration, action in
        Task { @MainActor in
            try? await Task.sleep(for: duration)
            action()
        }
    }
}

@MainActor @Observable
final class RemoteControl {
    /// The user's devices, as the hub lists them.
    var devices: [PlaybackDevice] = []
    /// The other device playing now; nil while this iPhone plays or nothing does.
    var playingOn: PlaybackDevice? {
        didSet {
            // Another device or none: a held volume was for the one before.
            guard playingOn?.id != oldValue?.id else { return }
            volumeHold.end(volumeHold.generation)
        }
    }
    /// The device a transfer is waiting on, for up to 10 s.
    var connecting: String?
    private(set) var connected = false
    var banner: RemoteBanner?
    /// The volume of the device playing elsewhere (0–1), when it has one.
    var volume: Double? { playingOn?.supportsVolume == true ? state?.volume.map { min(1, max(0, $0)) } : nil }
    /// #306's hold for Play on's volume row: the value set here shows until its report comes.
    var volumeHold = VolumeHold()
    /// The volume to show: the held one while a change from here waits for its report, else the reported one.
    var shownVolume: Double? { volume.map { volumeHold.value ?? $0 } }
    @ObservationIgnored var holdDuration = VolumeHold.duration
    /// Waits for the hold (real time in the app, a fake in the tests).
    @ObservationIgnored var volumeTimer: VolumeTimer = VolumeTimers.real
    /// Tests: sees each command in place of the hub.
    @ObservationIgnored var commandSent: ((HubCommand) -> Void)?

    @ObservationIgnored private(set) var thisDevice = ""
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored let player: Player
    @ObservationIgnored var hub: PlaybackHub?
    var state: HubState?
    @ObservationIgnored var queue: HubQueue?
    @ObservationIgnored var revision: Int64 = -1
    @ObservationIgnored var anchor: Double = 0
    @ObservationIgnored var anchorAt = Date()
    @ObservationIgnored var queueDirty = true
    @ObservationIgnored var reportPending = false
    @ObservationIgnored var heartbeat: Task<Void, Never>?
    @ObservationIgnored var ticking: Task<Void, Never>?
    @ObservationIgnored var connectingVersion = 0
    /// The device this iPhone last asked to play, so its TransferFailed (sent a moment after the 10 s spinner
    /// ends) still finds who asked.
    @ObservationIgnored var asked: String?
    /// The TakeOver this iPhone is playing for, until the server reports it active (echoed as transferId).
    @ObservationIgnored var transfer: String?
    /// Counts failed transfers; Now playing closes Play on when it changes (a failed transfer shows the menu closed).
    var transferFailures = 0
    @ObservationIgnored var problemDevice: String?
    @ObservationIgnored var problemCount = 0
    @ObservationIgnored var problemVersion = 0
    /// When the other device paused, in this iPhone's clock: the silence stays 5 minutes after it (task 374).
    @ObservationIgnored var remotePausedAt: Date?
    @ObservationIgnored var silenceVersion = 0
    /// This iPhone's clock (tests set it).
    @ObservationIgnored var now: () -> Date = Date.init
    /// Lock screen and in-app commands that came while the hub was down (the app was woken from a suspension). Sent
    /// after the hub is back if they are under `commandWait` old.
    @ObservationIgnored var waiting: [(command: HubCommand, at: Date)] = []
    static let commandWait: TimeInterval = 10
    /// Task 374's lines: waiting commands and the silence across a hub drop.
    nonisolated static let log = Log.hub
    /// When the hub dropped while another device played (nil: it did not, or it is back). The silence stays for
    /// `SilentSessionRule.reconnectLimit` after it.
    @ObservationIgnored private(set) var droppedAt: Date?

    /// What another device played when the server went away (RemoteControl+Resume).
    @ObservationIgnored var lost: LostPlayback?
    /// The music is starting again there.
    @ObservationIgnored var resuming = false
    @ObservationIgnored var resumeVersion = 0
    /// Waits for the resume (real time in the app, a fake in the tests).
    @ObservationIgnored var resumeTimer: VolumeTimer = VolumeTimers.real

    /// The messages that couldn't be read, by name. The state was asked for again once for each: not again until one of
    /// that name can be read, or the hub is back after a drop.
    @ObservationIgnored private var unreadable: Set<String> = []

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
        listen(to: hub)
        self.hub = hub
        hub.start()
    }

    private func listen(to hub: PlaybackHub) {
        hub.onConnected = { [weak self] in Task { await self?.register() } }
        hub.onDisconnected = { [weak self] in self?.disconnected() }
        hub.onMessage = { [weak self] target, args in self?.receive(target, args) }
        hub.onUnreadable = { [weak self] text in self?.bad("text", HubError(message: "not a hub message"), text) }
    }

    /// Signed out: leave the hub; this iPhone plays on its own.
    func disconnect() {
        let wasRemote = player.isRemote
        hub?.stop()
        hub = nil
        disconnected()
        forgetPlayback()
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

    /// How long the last report may take before the hub closes anyway.
    static let leaveLimit: Duration = .seconds(2)

    /// Signing out: this iPhone stops being the player. The hub leaves this object with a last "paused" report (the
    /// queue and position as they are now, so call it before the player is cleared) and closes once it is sent.
    /// Without the report the other devices saw this iPhone play on until the server's 20 s were over. `disconnect()`
    /// after this finds no hub, and a new sign-in makes its own.
    func leave() {
        // The server ignores the report from a device that isn't the player. With nothing to play it is sent too: mpv
        // starts unpaused, so the hub can hold this iPhone as playing from its launch.
        let leaving = hub, wasPlayer = connected && !player.isRemote
        let queue = wasPlayer && queueDirty ? player.queue.map(HubItemReport.init) : nil
        let state = wasPlayer ? stateReport(playing: false) : nil
        hub = nil
        leaving?.onMessage = nil; leaving?.onUnreadable = nil; leaving?.onConnected = nil; leaving?.onDisconnected = nil
        disconnect()
        guard let leaving else { return }
        guard let state, leaving.fresh else { return leaving.stop() }
        Task {
            // Closing the hub ends a call that waits for its answer.
            let limit = Task {
                try? await Task.sleep(for: Self.leaveLimit)
                if !Task.isCancelled { leaving.stop() }
            }
            do {
                if let queue { try await leaving.invoke("ReportQueue", queue) }
                try await leaving.invoke("ReportState", state)
            } catch { Log.hub.error("playback hub, leaving: \(error.localizedDescription, privacy: .public)") }
            limit.cancel()
            leaving.stop()
        }
    }

    #if DEBUG
    /// Tests: on this hub, registered.
    func connectedForTesting(_ hub: PlaybackHub) { self.hub = hub; connected = true; listen(to: hub) }
    #endif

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

    /// `again`: on the same connection, after a message that couldn't be read. A state that is newer here stays.
    private func register(again: Bool = false) async {
        guard let hub else { return }
        do {
            let data = try await hub.invoke("Register", true, false)
            let snapshot = try PlaybackHub.decoder.decode(HubSnapshot.self, from: data)
            guard hub === self.hub else { return }
            connected = true
            app?.reachability.hubConnected = true
            devices = snapshot.devices
            // The server's numbers start again when it restarts: nothing from before counts as newer.
            if !again {
                revision = -1
                queue = nil
            }
            let s = snapshot.state
            queueChanged(snapshot.queue)
            droppedAt = nil
            stateChanged(s)
            if !again { serverIsBack(s) }
            sendWaiting()
            updateSilence()
            if again { return }
            // Still playing here: tell everyone.
            queueDirty = true
            if !player.isRemote, !player.paused { localChanged(queue: true) }
        } catch {
            // A bad answer names its field. The socket's own errors can hold the hub's URL, which has the token.
            let text = error is DecodingError || error is HubError ? String(describing: error) : error.localizedDescription
            Log.hub.error("playback hub register: \(text, privacy: .public)")
        }
    }

    func disconnected() {
        keepPlayback()
        connected = false
        unreadable = []
        app?.reachability.hubConnected = false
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

    /// A message is read whole before it changes anything, so after one that can't be read all is as before.
    private func receive(_ target: String, _ args: [Data]) {
        Log.hub.debug("playback hub ← \(target, privacy: .public)")
        do {
            try apply(target, args)
            unreadable.remove(target)
        } catch { bad(target, error, args.map { String(decoding: $0, as: UTF8.self) }.joined(separator: ",")) }
    }

    private func apply(_ target: String, _ args: [Data]) throws {
        func read<T: Decodable>() throws -> T {
            guard let first = args.first else { throw HubError(message: "no argument") }
            return try PlaybackHub.decoder.decode(T.self, from: first)
        }
        guard let message = HubMessage(rawValue: target) else { throw HubError(message: "unknown message") }
        switch message {
        case .DevicesChanged: devicesChanged(try read())
        case .StateChanged: stateChanged(try read())
        case .QueueChanged: queueChanged(try read())
        case .ExecuteCommand:
            let c: HubCommand = try read()
            if let field = c.missingField { throw HubError(message: "\(c.kind.rawValue) without \(field)") }
            execute(c)
        case .TakeOver: takeOver(try read())
        case .Stop: stop()
        case .TransferFailed:
            let f: HubTransferFailed = try read()
            // This iPhone's own TakeOver failed (timed out before it started): drop it.
            if let id = f.transferId, id == transfer { transfer = nil; stop() } else { failed(f.deviceId, f.reason) }
        case .Problem: problem(try read())
        }
    }

    /// A message that can't be read: logs it and asks for the state again, once.
    private func bad(_ name: String, _ error: any Error, _ text: String) {
        Log.hub.error("playback hub, bad \(name, privacy: .public): \(String(describing: error), privacy: .public) in \(text.prefix(500), privacy: .public)")
        guard connected, unreadable.insert(name).inserted else { return }
        Task { await register(again: true) }
    }
}
