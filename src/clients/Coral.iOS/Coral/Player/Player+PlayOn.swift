import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

extension Player {
    /// Sends a control to the playing device. False when this iPhone plays (the caller carries on locally).
    func send(_ command: HubCommand) -> Bool {
        guard let remote, !mirroring else { return false }
        remote(command)
        return true
    }

    struct Mirrored {
        var items: [QueueItem]
        var index: Int?
        var playing: Bool
        var position: Double
        var shuffle: Bool
        var unshuffled: [UUID]
        var repeatMode: RepeatMode
        var autoplay: Bool
        var context: PlaybackContext?
        var source: String
        /// The device that plays (Play on): the lock screen names it after the artist.
        var device: String? = nil
    }

    /// Shows another device's playback (queue, position, modes) without playing or sending anything.
    func mirror(_ s: Mirrored) {
        mirroring = true
        defer { mirroring = false }
        let queueChanged = queue.map(\.id) != s.items.map(\.id)
        mirroredDevice = s.device
        let trackChanged = current?.id != s.index.flatMap { s.items.indices.contains($0) ? s.items[$0].id : nil }
        // The first hub state can come before the library loaded, so its item had no cover yet: a later one with the
        // cover loads it (the lock screen showed the no-cover tile until the track changed).
        let artworkChanged = current?.artwork != s.index.flatMap { s.items.indices.contains($0) ? s.items[$0].artwork : nil }
        generation += 1
        loaded = []
        startsAt = nil
        let tunes = mix.tunes
        queue = s.items
        unshuffled = s.unshuffled
        index = s.index.flatMap { queue.indices.contains($0) ? $0 : nil }
        duration = current.map { Double($0.track.durationInSeconds) } ?? 0
        position = s.position
        paused = !s.playing
        buffering = false
        error = nil
        canSkipError = false
        shuffle = s.shuffle
        repeatMode = s.repeatMode
        autoplay = s.autoplay
        context = s.context
        source = s.source
        if trackChanged || artworkChanged || tunes != mix.tunes, let item = current { loadArtwork(item) } else { updateNowPlaying() }
        if queueChanged { reseed() }
    }

    /// Moves the seek bar on while another device plays.
    func tick(position p: Double) {
        guard isRemote else { return }
        position = duration > 0 ? min(p, duration) : p
    }

    /// Carries on here from another device's state (TakeOver, Play here): its queue, at its position.
    func resume(_ s: Mirrored) {
        remote = nil
        mirroring = true
        queue = s.items
        unshuffled = s.unshuffled
        shuffle = s.shuffle
        repeatMode = s.repeatMode
        autoplay = s.autoplay
        context = s.context
        source = s.source
        mirroring = false
        mpv.command(["set", "loop-file", repeatMode == .one ? "inf" : "no"])
        if let i = s.index, queue.indices.contains(i) {
            load(i, at: s.position, play: s.playing, takenOver: true)
        } else {
            index = nil
            paused = true
        }
        reseed()
        changed?(true)
    }

    /// Signed out while another device played: nothing to show any more, here or on the lock screen.
    func clearNowPlaying() {
        mirror(Mirrored(items: [], index: nil, playing: false, position: 0, shuffle: shuffle, unshuffled: [],
                        repeatMode: repeatMode, autoplay: autoplay, context: nil, source: ""))
    }

    /// Another device took over (the hub's Stop): stop playing here and let the audio session go. The silence keeps
    /// it when it takes over.
    func halt() {
        endPlay()
        generation += 1
        loaded = []
        mpv.command(["stop"])
        mpv.setPause(true)
        mirroring = true
        paused = true
        mirroring = false
        buffering = false
        // In the silence's chain, so a silence starting now keeps the session.
        silence.chain { [silence] in
            guard !silence.holding else { return }
            await Task.detached { try? AVAudioSession.sharedInstance().setActive(false, options: .notifyOthersOnDeactivation) }.value
        }
    }

    /// Signed out: the music stops, and the player is as after a fresh start, here and on the lock screen. Sends no
    /// Play on command: another device that plays goes on. Returns the reports of what was heard, still on their way.
    @discardableResult
    func signedOut() -> Task<Void, Never>? {
        remote = nil
        halt()
        seeding?.cancel(); seeding = nil; seed = nil
        prefetch.clear()
        // No hub report for any of this.
        mirroring = true
        queue = []; index = nil; source = ""; context = nil
        unshuffled = []; similarRun = false
        shuffle = false; repeatMode = .off
        // Mirroring another device can have changed it; the saved one is this iPhone's.
        autoplay = UserDefaults.standard.object(forKey: "autoplay") as? Bool ?? true
        waiting = false; position = 0; duration = 0
        mirroring = false
        mpv.command(["set", "loop-file", "no"])
        recommendations = []; recommendationSeeds = [:]; recommendationsLoaded = false; recommendationsShown = 10
        played = []
        error = nil; canSkipError = false
        playing = nil; appended = nil
        artworkImage = nil; artwork = nil; mirroredDevice = nil
        updateNowPlaying()
        return reports
    }

    /// Hub commands that address queue entries: Move by item id (nil: to the top).
    func moveItem(_ id: UUID, after: UUID?) {
        let mine = queue.filter { !$0.auto }
        guard let from = mine.firstIndex(where: { $0.id == id }) else { return }
        var rest = mine
        rest.remove(at: from)
        var to = 0
        if let after {
            guard let a = rest.firstIndex(where: { $0.id == after }) else { return }
            to = a + 1
        }
        move(fromOffsets: [from], toOffset: to > from ? to + 1 : to)
    }

    func jump(toItem id: UUID) {
        if let i = queue.firstIndex(where: { $0.id == id }) { jump(to: i) }
    }

    func removeItems(_ ids: Set<UUID>) {
        remove(atOffsets: IndexSet(queue.indices.filter { ids.contains(queue[$0].id) }))
        reseed()
    }
}
