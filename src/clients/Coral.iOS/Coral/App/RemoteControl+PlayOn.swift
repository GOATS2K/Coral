import Foundation
import os
import Observation

extension RemoteControl {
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
                Log.hub.error("playback hub Transfer: \(error.localizedDescription, privacy: .public)")
                failed(deviceId, .Declined)
            }
        }
    }

    /// Went offline's Play here: carry on here from where the other device stopped.
    func playHere() {
        banner = nil
        let kept = lost?.music
        forgetPlayback()
        guard var m = kept ?? mirrored() else { return player.setPaused(false) }
        m.playing = true
        if kept == nil { m.position = anchor }
        player.resume(m)
    }

    /// The volume row's slider (only shown for a device that has one).
    func setVolume(_ v: Double) {
        send(HubCommand(kind: .SetVolume, volume: min(1, max(0, v))))
    }

    /// A change from this iPhone (a drag step, a VoiceOver step): holds it until 1 s after the last change,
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

    func failed(_ deviceId: String, _ reason: HubTransferFailure) {
        if resuming, lost?.device.id == deviceId { return offerResume() }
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

    func problem(_ p: HubProblem) {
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
