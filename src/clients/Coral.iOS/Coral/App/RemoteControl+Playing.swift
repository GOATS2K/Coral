import Foundation
import os
import Observation

extension RemoteControl {
    // MARK: Being the player

    func takeOver(_ t: HubTakeOver) {
        // Echoed on reports until the server makes this iPhone the player (transfer-timeout).
        transfer = t.transferId.flatMap { $0 == "00000000-0000-0000-0000-000000000000" ? nil : $0 }
        queue = t.queue
        state = t.state
        revision = max(revision, t.state.revision)
        anchor = HubPosition.seconds(t.state.positionMs)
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

    func stop() {
        transfer = nil
        enterRemote()
        if let active = state?.activeDeviceId, active != thisDevice {
            playingOn = devices.first { $0.id == active } ?? playingOn
        }
        mirrorNow()
        updateSilence()
    }

    func execute(_ c: HubCommand) {
        Log.hub.debug("playback hub command \(String(describing: c.kind), privacy: .public) (remote \(self.player.isRemote, privacy: .public))")
        guard !player.isRemote else { return }
        switch c.kind {
        case .Play: player.setPaused(false)
        case .Pause: player.setPaused(true)
        case .Next: player.next()
        case .Previous: player.previous()
        case .Seek: if let ms = c.positionMs { player.seek(to: HubPosition.seconds(ms)) }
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
            let playlist = c.context?.kind == .Playlist ? c.context?.id : nil
            let items = all.map { QueueItem(track: $0, artwork: app?.catalog.artwork($0.album.id), playlist: playlist) }
            player.play(items, at: c.start, from: c.context?.name ?? "", context: Player.context(c.context))
        case .PlayNext:
            for t in tracks(c).reversed() { player.playNext(t) }
        case .AddToQueue:
            for t in tracks(c) { player.enqueue(t) }
        case .PlayInterlude:
            if let t = tracks(c).first { player.playRecommendation(t) }
        }
    }

    /// The command's tracks as the server filled them in. Missing ones are reported (NotFound).
    func tracks(_ c: HubCommand) -> [Track] {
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

    func report(problem track: Track) {
        guard connected, !player.isRemote else { return }
        send(problem: HubProblem(deviceId: thisDevice, trackId: track.id, reason: .Other, message: nil))
    }

    func send(problem: HubProblem) {
        guard let hub else { return }
        Task { try? await hub.invoke("ReportProblem", problem) }
    }

    /// The player changed here: report it (once per burst of changes) while this iPhone is the player.
    func localChanged(queue changedQueue: Bool) {
        if changedQueue { queueDirty = true }
        // Music started here. `paused` alone doesn't say so: mpv reports "not paused" when it starts, with nothing playing.
        if let lost, !player.isRemote, !player.paused, let played = player.playedAt, played > lost.at { forgetPlayback() }
        guard !player.isRemote, !player.mirroring, connected, !reportPending else { return }
        if !player.paused, banner?.sticky == true { banner = nil }
        reportPending = true
        Task {
            try? await Task.sleep(for: .milliseconds(100))
            reportPending = false
            await report()
        }
    }

    func report() async {
        guard !player.isRemote, connected, let hub else { return }
        // Just woken from a suspension: what's buffered may say another device took over. Wait for the hub to catch
        // up (or reconnect) instead of claiming the music with a stale report.
        guard hub.fresh else { return Log.hub.debug("playback hub: not reporting, nothing heard for a while") }
        if queueDirty {
            queueDirty = false
            let items = player.queue.map(HubItemReport.init)
            do { try await hub.invoke("ReportQueue", items) } catch { Log.hub.error("playback hub ReportQueue: \(error.localizedDescription, privacy: .public)") }
        }
        let p = player
        // Not playing until the audio has started (Player.waiting), so other devices' clocks start with it.
        let r = stateReport(playing: !p.paused && !p.waiting)
        do { try await hub.invoke("ReportState", r) } catch { Log.hub.error("playback hub ReportState: \(error.localizedDescription, privacy: .public)") }
        if !p.paused, heartbeat == nil { beat() }
    }

    /// What this iPhone's player reports as its state.
    func stateReport(playing: Bool) -> HubStateReport {
        let p = player
        return HubStateReport(currentItemId: p.current?.id.hub, interlude: nil, isPlaying: playing, positionMs: HubPosition.ms(p.position),
                              shuffle: p.shuffle, unshuffledOrder: p.unshuffledOrder?.map(\.hub), repeat: p.repeatMode.hub,
                              autoplay: p.autoplay, volume: nil,
                              context: Player.hubContext(p.context, source: p.source, playlist: p.current?.playlist),
                              transferId: transfer)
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
}
