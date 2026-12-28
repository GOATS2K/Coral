import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

extension Player {
    // MARK: Queue → mpv

    func nextIndex(after i: Int) -> Int? {
        if i + 1 < queue.count { return i + 1 }
        return repeatAll ? 0 : nil
    }

    /// `takenOver`: carried on from another device, which logged the play.
    func load(_ i: Int, at start: Double = 0, play: Bool = true, takenOver: Bool = false) {
        guard queue.indices.contains(i) else { return }
        // Another track, or the same one again: the play before ends here.
        endPlay()
        loadedAt = Date()
        TrackTiming.mark("load start \(i): \(queue[i].track.title)")
        defer { TrackTiming.mark("load end") }
        generation += 1
        let gen = generation
        holdNowPlaying = true
        // Now, before the audio session and the link: the controls show Pause and the loading ring while they load,
        // and Play on knows that this iPhone started playing.
        wantsPlay = play
        paused = !play
        index = i
        startsAt = start
        self.takenOver = takenOver
        position = start
        duration = Double(queue[i].track.durationInSeconds)
        error = nil
        canSkipError = false
        buffering = true
        wait(from: start)
        loaded = []
        let item = queue[i]
        holdNowPlaying = false
        updateNowPlaying()
        loadArtwork(item)
        Task {
            // Claim the (non-mixable) session up front so iOS treats Coral as the Now Playing app. The silence
            // ends first.
            silence.set(false)
            await silence.settled()
            // Another load or a sign-out came first: leave the session alone.
            guard gen == generation else { return }
            await Task.detached { try? AVAudioSession.sharedInstance().setActive(true) }.value
            guard let url = await streamURL(item.track), gen == generation else { return }
            playing = url
            TrackTiming.mark("mpv loadfile")
            // A seek can have come while the link loaded.
            let start = startsAt ?? start
            givenStart = start
            mpv.expect(from: start)
            mpv.command(["loadfile", url.absoluteString, "replace"] + (start > 0 ? ["-1", "start=\(start)"] : []))
            // Pause or Play can have come while the link loaded.
            mpv.setPause(!wantsPlay)
            // mpv reports pause only when it changes; after a failed track or the end of the queue it may already
            // be unpaused, so the state is set here rather than waiting for an event that won't come. Set again: an
            // event from before this load can have changed it.
            paused = !wantsPlay
            // The queue can have been reordered while the link loaded: the track's place now.
            loaded = index.map { [$0] } ?? []
            appendNext(gen)
            prefetchAhead()
        }
        app?.catalog.remember(item.track)
        played.insert(item.track.id)
        lineUpAuto()
        if !takenOver { startPlay(item) }
    }

    /// Queue up the following track in mpv so it starts gaplessly.
    private func appendNext(_ gen: Int) {
        guard app?.settings.gapless != false, let i = index, let n = nextIndex(after: i) else { return }
        let track = queue[n].track
        Task {
            guard let url = await streamURL(track), gen == generation, index == i, loaded == [i] else { return }
            mpv.command(["loadfile", url.absoluteString, "append"])
            loaded.append(n)
            appended = url
        }
    }

    /// Shuffle from the queue page: the whole queue in a new random order, starting now.
    func shuffleAll() {
        let mine = queue.filter { !$0.auto }
        guard !mine.isEmpty else { return }
        if send(HubCommand(kind: .SetShuffle, on: true)) { return }
        similarRun = false
        dropPendingAuto()
        unshuffled = shuffle ? unshuffled : mine.map(\.id)
        let order = mine.shuffled()
        withoutReshuffle { shuffle = true }
        queue = order
        load(0)
        reseed()
    }

    /// Shuffle turned on: the user's tracks after the playing one, in a random order.
    func shuffleUpcoming() {
        guard reshuffling else { return }
        unshuffled = queue.filter { !$0.auto }.map(\.id)
        guard let i = index else { return }
        dropPendingAuto()
        editQueue { q in
            let rest = q[(i + 1)...].filter { !$0.auto }.shuffled()
            q = Array(q[...i]) + rest
        }
        reseed()
    }

    /// Shuffle turned off: back to the order the tracks were queued in, carrying on from the playing one.
    func unshuffle() {
        guard !unshuffled.isEmpty else { return refreshNext() }
        let rank = Dictionary(unshuffled.enumerated().map { ($1, $0) }, uniquingKeysWith: { first, _ in first })
        dropPendingAuto()
        editQueue { q in
            // Tracks added while shuffled keep their order, after the rest.
            q = q.filter { !$0.auto }.enumerated().sorted { (rank[$0.element.id] ?? Int.max, $0.offset) < (rank[$1.element.id] ?? Int.max, $1.offset) }.map(\.element)
        }
        unshuffled = []
        reseed()
    }

    /// Shuffle, repeat or the queue changed: replace whatever mpv was going to play next.
    func refreshNext() {
        guard let i = index, !loaded.isEmpty else { return }
        generation += 1
        mpv.command(["playlist-clear"]) // keeps the playing entry
        loaded = [i]
        appendNext(generation)
        prefetchAhead()
    }

    /// The server's link for a track at the current quality.
    func serverLink(_ track: Track) async throws -> URL? {
        guard let api = app?.api else { return nil }
        // Original: the stored file, which mpv plays as is. A bitrate: AAC over HLS, encoded as it plays (the server
        // only converts lossless sources; MP3 and AAC files come through untouched).
        let query: Operations.GetStream.Input.Query = if let br = app?.quality.bitrate {
            .init(delivery: "hls:fmp4", quality: "aac:\(br)")
        } else {
            .init(delivery: "original", quality: "original")
        }
        let link = try await api.run { try await $0.getStream(path: .init(trackId: track.id), query: query).ok.body.json.link }
        return api.rebase(link)
    }

    /// Load ahead: keep the next `loadAhead` songs on disk (Original quality only, see Prefetch).
    private func prefetchAhead() {
        // Shuffle picks the next song at random, so there's nothing to fetch ahead.
        guard app?.quality.bitrate == nil, let n = app?.settings.loadAhead, n > 0, var i = index else { prefetch.keep([], playing: current?.track.id); return }
        var wanted: [(id: String, url: () async -> URL?)] = []
        while wanted.count < n, let next = nextIndex(after: i), next != index {
            let track = queue[next].track
            if !wanted.contains(where: { $0.id == track.id }) {
                wanted.append((track.id, { [weak self] in try? await self?.fetchLink(track) }))
            }
            i = next
        }
        prefetch.keep(wanted, playing: current?.track.id)
    }

    private func streamURL(_ track: Track) async -> URL? {
        if let f = app?.downloads.local(track.id) { return f }
        if app?.quality.bitrate == nil, let f = prefetch.local(track.id) { return f }
        do {
            return try await fetchLink(track)
        } catch APIError.unreachable {
            // The server can't be reached; try the same track again shortly.
            self.error = "Can’t reach your Coral server. Retrying…"
            buffering = false
            let gen = generation
            Task { @MainActor in
                try? await Task.sleep(for: retryDelay)
                if gen == generation, error != nil, let i = index { load(i, at: startsAt ?? 0, play: wantsPlay, takenOver: takenOver) }
            }
            return nil
        } catch {
            self.error = error.localizedDescription
            buffering = false
            PlayLog.add("no link for \(track.id) “\(track.title)”: \(error.localizedDescription)")
            return nil
        }
    }

    // MARK: mpv events

    func handle(_ e: MPV.Event) {
        if isRemote {
            // Another device plays; mpv was halted and its late events mustn't touch the state shown.
            if case .idle(let i) = e { idle = i }
            return
        }
        // The new track's link still loads: mpv holds the track before, and its events are about that one.
        if loaded.isEmpty, !idle {
            if case .idle(let i) = e { idle = i }
            return
        }
        switch e {
        case .pause(let p):
            // mpv starts unpaused and says so before anything plays.
            guard current != nil else { return }
            paused = p
            if p { play?.report() }
        case .timePos(let t):
            // MPV's PositionThrottle sends a few values a second, and every value until audio flows after a load or
            // seek. While waiting, small steps (a late value from the track before, a keyframe just before the
            // target) leave the seek bar where it is.
            if Date().timeIntervalSince(loadedAt) < 3, t - position > 5 { TrackTiming.mark("time-pos jumped \(position) → \(t) right after a track change") }
            if waiting, !paused, t > waitingFrom + 0.05 { position = t; waiting = false }
            heard(t)
            if !waiting || abs(t - position) >= 0.25 || t < position { position = t }
        case .duration(let d):
            if d > 0 { duration = d; updateNowPlaying() }
        case .buffering(let b):
            buffering = b
        case .idle(let i):
            idle = i
            if i, loaded.count <= 1, let cur = index, !buffering {
                // Gapless off: nothing was appended, so start the next song now.
                if app?.settings.gapless == false, error == nil, let n = nextIndex(after: cur) { return load(n) }
                // Played past the end of the queue. Pause mpv too, so its pause state matches ours.
                endPlay()
                mpv.setPause(true)
                paused = true
                position = 0
                updateNowPlaying()
            }
        case .fileLoaded:
            buffering = false
            if let to = startsAt, !loaded.isEmpty {
                startsAt = nil; takenOver = false; idle = false
                // A seek that came after mpv got the link, which mpv refuses before the file is there.
                if to != givenStart { seekMPV(to: to) }
            }
        case .endFile(let err):
            if let err {
                // Can't play: plain copy; the raw mpv error goes to the log only.
                error = "Can’t play this track. The file may be missing or damaged. Skipping to the next one…"
                canSkipError = true
                buffering = false
                startsAt = nil; takenOver = false
                Log.player.error("mpv end-file error: \(err, privacy: .public)")
                endPlay()
                if let t = current?.track {
                    couldNotPlay?(t)
                    PlayLog.add("can't play \(t.id) “\(t.title)” from \(playing.map(PlayLog.strip) ?? "?"): \(err)")
                }
                // A song that can't play is skipped on its own: stop on the broken song long
                // enough to read the line, then move to the next one. mpv doesn't run on into the entry we had
                // appended for gapless playback; next() loads it afresh.
                generation += 1
                let gen = generation
                Task { [weak self] in
                    try? await Task.sleep(for: .seconds(2.5))
                    guard let self, gen == generation, canSkipError, let i = index, let n = nextIndex(after: i) else { return }
                    load(n, play: wantsPlay)
                }
                loaded = []
                mpv.command(["stop"])
                mpv.setPause(true)
                paused = true
                position = 0
                updateNowPlaying()
            }
        case .playlistPos(let p):
            // mpv moved on to the entry we appended: the next track started on its own.
            // (Not after a track failed: that stops on the failed track, see .endFile.)
            TrackTiming.mark("mpv playlist-pos \(p), loaded \(loaded), index \(index.map(String.init) ?? "nil")")
            guard !canSkipError, p > 0, p < loaded.count else { return }
            let n = loaded[p]
            guard queue.indices.contains(n) else { return }
            playing = appended
            for _ in 0..<p { mpv.command(["playlist-remove", "0"]) }
            loaded = Array(loaded[p...])
            holdNowPlaying = true
            index = n
            loadedAt = Date()
            position = 0
            duration = Double(queue[n].track.durationInSeconds)
            holdNowPlaying = false
            loadArtwork(queue[n])
            updateNowPlaying()
            app?.catalog.remember(queue[n].track)
            played.insert(queue[n].track.id)
            lineUpAuto()
            startPlay(queue[n])
            appendNext(generation)
        }
    }

    /// Counts a position from mpv toward the play's listened time. Until audio flows after a load or seek
    /// (`waiting`), positions are only starting points.
    func heard(_ t: Double) {
        guard let p = play else { return }
        if waiting { return p.jumped() }
        // Repeat one loops the file in mpv: each time round is a new play.
        if repeatMode == .one, let item = current, p.loopedBack(t, duration: duration) {
            startPlay(item)
            play?.heard(t)
            return
        }
        p.heard(t)
    }

    #if DEBUG
    /// Tests: feeds an mpv event as if mpv sent it.
    func handleForTesting(_ e: MPV.Event) { handle(e) }
    /// Tests: mpv's playlist as if the next track had been appended for gapless playback.
    func setLoadedForTesting(_ l: [Int]) { loaded = l }
    #endif
}
