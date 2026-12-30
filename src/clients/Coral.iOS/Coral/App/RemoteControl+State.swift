import Foundation
import os
import Observation

extension RemoteControl {
    // MARK: State from the server

    func devicesChanged(_ list: [PlaybackDevice]) {
        devices = list
        if let target = asked, list.contains(where: { $0.id == target && $0.isActive }) { connecting = nil; asked = nil }
        if let on = playingOn { playingOn = list.first { $0.id == on.id } ?? on }
        // Went offline stays until Play here, a swipe, or the device coming back.
        if let b = banner, b.sticky, let id = b.deviceId, list.contains(where: { $0.id == id && $0.isOnline }) {
            banner = nil
            if lost?.device.id == id { resumeSoon() }
        }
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
        anchor = HubPosition.seconds(s.positionMs) + (s.isPlaying ? max(0, s.serverTime.timeIntervalSince(s.updatedAt)) : 0)
        anchorAt = Date()

        guard let active = s.activeDeviceId else {
            if player.isRemote, let gone = playingOn {
                // Went offline: the playing device dropped off (after the server's 20 s grace).
                player.remote = nil
                mirrorNow(playing: false)
                banner = .wentOffline(gone)
            }
            playingOn = nil
            return
        }
        // Resuming: the device is the player before its music starts.
        if s.isPlaying || !resuming { forgetPlayback() }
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
            Log.hub.info("playback hub: \(active, privacy: .public) took over while this iPhone wasn't listening; stopping here")
            player.halt()
        }
        enterRemote()
        playingOn = devices.first { $0.id == active }
            ?? PlaybackDevice(id: active, name: "Another device", kind: .Web, isOnline: true, isActive: true, canPlay: true,
                              supportsVolume: false, lastActiveAt: nil)
        mirrorNow()
    }

    func enterRemote() {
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
    func send(_ c: HubCommand, since: Date? = nil) {
        var c = c
        if c.kind == .Move {
            // The interlude isn't in the player's queue: it shows after the current item.
            if let i = state?.interlude, c.afterItemId == i.itemId { c.afterItemId = state?.currentItemId }
            moved(c)
        }
        if let commandSent { commandSent(c); return }
        guard let hub else { return }
        // Just woken from a suspension (a lock screen tap): the socket may be gone. Reconnect, then send.
        guard hub.fresh else { return wait(c, since: since) }
        Task {
            do { try await hub.invoke("Command", c) } catch {
                Log.hub.error("playback hub command \(String(describing: c.kind), privacy: .public): \(error.localizedDescription, privacy: .public)")
                // Only a command that never reached the hub waits. One the hub refused stays refused.
                if Self.lostConnection(error) { wait(c, since: since) }
            }
        }
    }

    /// A state that comes before the player's new queue keeps showing the move.
    private func moved(_ c: HubCommand) {
        guard var items = queue?.items, let from = items.firstIndex(where: { $0.itemId == c.itemId }) else { return }
        let item = items.remove(at: from)
        var to = 0
        if let after = c.afterItemId {
            guard let a = items.firstIndex(where: { $0.itemId == after }) else { return }
            to = a + 1
        }
        items.insert(item, at: to)
        queue?.items = items
    }

    /// The call never reached the hub: the connection was down or dropped, or the socket could not send.
    static func lostConnection(_ error: any Error) -> Bool {
        guard let e = error as? HubError else { return true }
        return e.lostConnection
    }

    func wait(_ c: HubCommand, since: Date? = nil) {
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
    func sendWaiting() {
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

    func mirrored() -> Player.Mirrored? {
        guard let s = state else { return nil }
        var ids = UniqueIds(), orderIds = UniqueIds()
        var items = (queue?.items ?? []).compactMap { item($0, &ids) }
        var index = items.firstIndex { $0.id.hub == s.currentItemId }
        if let interlude = s.interlude, let it = item(interlude, &ids) {
            let at = min((index ?? -1) + 1, items.count)
            items.insert(it, at: at)
            index = at
        }
        return Player.Mirrored(items: items, index: index, playing: s.isPlaying, position: positionNow(), shuffle: s.shuffle,
                               unshuffled: (s.unshuffledOrder ?? []).compactMap(UUID.init(uuidString:)).map { orderIds.take($0) },
                               repeatMode: .init(s.repeat), autoplay: s.autoplay, context: Player.context(s.context),
                               source: s.context?.name ?? "", device: playingOn?.name)
    }

    private func item(_ i: HubItem, _ ids: inout UniqueIds) -> QueueItem? {
        guard let t = i.track, let id = UUID(uuidString: i.itemId) else { return nil }
        return QueueItem(id: ids.take(id), track: t, artwork: app?.catalog.artwork(t.album.id), auto: i.auto, playlist: i.playlistId, seedTrackId: i.seedTrackId)
    }

    /// Shows the server's state in the player, with the position brought up to now.
    func mirrorNow(playing: Bool? = nil) {
        // Resuming: the restarted server's queue is still empty.
        if resuming, queue?.items.isEmpty != false { return }
        guard var m = mirrored() else { return }
        if let playing { m.playing = playing }
        player.mirror(m)
    }

    private func positionNow() -> Double {
        guard state?.isPlaying == true else { return anchor }
        return anchor + Date().timeIntervalSince(anchorAt)
    }
}
