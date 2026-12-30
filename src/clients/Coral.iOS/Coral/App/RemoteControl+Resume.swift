import Foundation
import os

/// Music on another device that stopped with the server, kept so it can go on.
struct LostPlayback {
    let device: PlaybackDevice
    let music: Player.Mirrored
    /// When the server was last heard.
    let at: Date
    /// The state's revision then. A restarted server counts from 0 again.
    let revision: Int64
}

/// The server restarts while another device plays: it forgets the player and the queue, and the device may restart with
/// it. This iPhone keeps both and starts the music again on that device. It never starts playing here by itself.
extension RemoteControl {
    /// A reconnect usually takes less (every time the iPhone wakes up): no message for those.
    static let dropNotice: Duration = .seconds(2)
    /// Time for the device to say that it still plays.
    static let resumeWait: Duration = .seconds(5)
    /// Time for the music to start again.
    static let resumeLimit: Duration = .seconds(10)
    /// After this the music doesn't start by itself.
    static let resumeAge: TimeInterval = 10 * 60

    /// The hub dropped while another device played: keeps what played, and where.
    func keepPlayback() {
        resuming = false
        guard lost == nil, player.isRemote, state?.isPlaying == true, let device = playingOn, var music = mirrored(), music.index != nil else { return }
        // A suspended iPhone notices the drop when it wakes up: the music is known to have played until the server was last heard.
        let heard = hub?.lastHeard ?? now()
        let at = now().timeIntervalSince(heard) > 30 ? heard : now()
        music.position = max(anchor, music.position - now().timeIntervalSince(at))
        lost = LostPlayback(device: device, music: music, at: at, revision: revision)
        after(Self.dropNotice) { [weak self] in
            guard let self, !self.connected else { return }
            self.banner = RemoteBanner(kind: device.kind, title: "Can’t reach your Coral server", serverGone: true)
        }
    }

    func forgetPlayback() {
        lost = nil
        resuming = false
        resumeVersion += 1
    }

    /// Registered again, and nothing plays.
    func serverIsBack(_ s: HubState) {
        guard let lost else { return }
        // The same server: the music ended while this iPhone was away.
        guard s.revision < lost.revision else { return forgetPlayback() }
        resumeSoon()
    }

    /// Waits for the device's own report, then goes on there.
    func resumeSoon() {
        after(Self.resumeWait) { [weak self] in
            guard let self, let lost = self.lost, self.connected, self.state?.activeDeviceId == nil else { return }
            if self.now().timeIntervalSince(lost.at) > Self.resumeAge { self.offerResume() } else { self.resumePlayback() }
        }
    }

    /// Starts the music again on the device it played on. Not there: the went offline card, until it comes back.
    func resumePlayback() {
        guard let lost, let hub else { return }
        guard devices.contains(where: { $0.id == lost.device.id && $0.isOnline && $0.canPlay }) else {
            banner = .wentOffline(lost.device)
            return
        }
        banner = nil
        resuming = true
        after(Self.resumeLimit) { [weak self] in self?.offerResume() }
        let version = resumeVersion, music = lost.music
        // The recommendations after the current track are left out: the device finds its own.
        let items = music.items.enumerated().filter { !$1.auto || $0 <= music.index ?? 0 }.map(\.element)
        // The queue is in the order it played, so shuffle is off. The take-over of an empty session turned repeat and
        // autoplay off too.
        var commands = [HubCommand(kind: .SetShuffle, on: false),
                        HubCommand(kind: .PlayTracks, trackIds: items.map(\.track.id), startIndex: music.index,
                                   context: Player.hubContext(music.context, source: music.source, playlist: music.items.first?.playlist)),
                        HubCommand(kind: .Seek, positionMs: HubPosition.ms(music.position))]
        if music.repeatMode != .off { commands.append(HubCommand(kind: .SetRepeat, repeat: music.repeatMode.hub)) }
        if music.autoplay { commands.append(HubCommand(kind: .SetAutoplay, on: true)) }
        Log.hub.info("playback hub: the server restarted, resuming on \(lost.device.id, privacy: .public)")
        Task {
            do {
                try await hub.invoke("Transfer", lost.device.id, false)
                for c in commands { try await hub.invoke("Command", c) }
            } catch {
                Log.hub.error("playback hub resume: \(error.localizedDescription, privacy: .public)")
                if version == resumeVersion { offerResume() }
            }
        }
    }

    /// The music didn't start again, or it stopped too long ago to start by itself.
    func offerResume() {
        guard let lost else { return }
        resuming = false
        resumeVersion += 1
        banner = RemoteBanner(kind: lost.device.kind, title: "\(lost.device.name) stopped playing", action: .resume, sticky: true)
    }

    private func after(_ time: Duration, _ action: @escaping @MainActor () -> Void) {
        resumeVersion += 1
        let version = resumeVersion
        resumeTimer(time) { [weak self] in if version == self?.resumeVersion { action() } }
    }
}
