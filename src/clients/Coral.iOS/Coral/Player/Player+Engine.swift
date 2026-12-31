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

    /// `samePlay`: the track goes on with its play (see `Player.samePlay`).
    func load(_ i: Int, at start: Double = 0, play: Bool = true, samePlay: Bool = false) {
        guard queue.indices.contains(i) else { return }
        // Another track, or the same one again: the play before ends here.
        if !samePlay { endPlay() }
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
        self.samePlay = samePlay
        position = start
        duration = Double(queue[i].track.durationInSeconds)
        error = nil
        canSkipError = false
        buffering = true
        wait(from: start)
        loaded = []
        let item = queue[i]
        // A track on the phone is all there: its fill stays while mpv opens it.
        clearLoaded()
        if file(for: item.track) != nil { loadedPart = 0...duration }
        mpv.watchLoaded(UIApplication.shared.applicationState != .background)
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
            var start = startsAt ?? start
            guard var stream = await stream(item.track, from: start), gen == generation else { return }
            // A seek can have come while the link loaded. A stream that grows was made for the time before it.
            while let to = startsAt, to != start {
                start = to
                guard stream.grows else { break }
                guard let again = await self.stream(item.track, from: to), gen == generation else { return }
                stream = again
            }
            // At the very end there can be no audio left, which mpv calls a broken file: start in the last second.
            let last = Double(item.track.durationInSeconds) - 1
            if stream.grows, last > 0, start > last {
                start = last
                startsAt = start
                wait(from: start)
            }
            playing = stream
            updateLoaded()
            TrackTiming.mark("mpv loadfile")
            givenStart = start
            setLoop()
            let inside = max(0, start - stream.start)
            mpv.expect(from: inside)
            mpv.command(["loadfile", stream.url.absoluteString, "replace"] + (inside > 0 ? ["-1", "start=\(inside)"] : []))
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
        if !samePlay { startPlay(item) }
    }

    /// The stream begins inside the track, so mpv has nothing before that.
    var startsInside: Bool { (playing?.start ?? 0) > 0 }

    /// Repeat one: mpv loops the file, but only one that begins where the track does. Without the loop the track ends,
    /// and `.idle` loads it from its beginning.
    func setLoop() {
        mpv.command(["set", "loop-file", repeatMode == .one && !startsInside ? "inf" : "no"])
    }

    /// Seeks in the track mpv has. Outside the part of it that is there, the track loads again from that time: the same
    /// play goes on.
    func seekLoaded(to seconds: Double) {
        let start = playing?.start ?? 0
        if playing?.grows == true, let i = index, seconds < start || seconds >= start + made {
            // Previous still counts from when the track began.
            let began = loadedAt
            load(i, at: seconds, play: wantsPlay, samePlay: true)
            loadedAt = began
            return
        }
        mpv.expect(from: seconds - start)
        mpv.command(["seek", String(seconds - start), "absolute"])
        updateLoaded()
    }

    func clearLoaded() {
        loadedRanges = LoadedRanges()
        loadedPart = nil
    }

    /// The seek bar's fill: the loaded range that holds the position. A file on the phone is all there, though mpv reads
    /// it bit by bit too. After a seek the last fill stays until mpv has loaded something there.
    func updateLoaded() {
        guard let playing else { return }
        var part = 0...max(0, duration)
        if !playing.url.isFileURL {
            // The position can be a little outside: a seek lands on the frame before or after it.
            let at = position - playing.start
            guard let i = loadedRanges.ranges.lastIndex(where: { $0.lowerBound - 1 <= at && at <= $0.upperBound + 1 }) else { return }
            let range = loadedRanges.ranges[i], start = playing.start + range.lowerBound
            let toEnd = loadedRanges.toEnd && i == loadedRanges.ranges.count - 1
            part = start...max(start, toEnd ? duration : playing.start + range.upperBound)
        }
        if part != loadedPart { loadedPart = part }
    }

    /// Queue up the following track in mpv so it starts gaplessly.
    private func appendNext(_ gen: Int) {
        guard app?.settings.gapless != false, let i = index, let n = nextIndex(after: i) else { return }
        // Repeat one without mpv's loop: the same track comes next.
        if repeatMode == .one, startsInside { return }
        let track = queue[n].track
        Task {
            guard let stream = await stream(track, from: 0), gen == generation, index == i, loaded == [i] else { return }
            mpv.command(["loadfile", stream.url.absoluteString, "append"])
            loaded.append(n)
            appended = stream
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

    /// The server's stream for a track at the current quality.
    func serverLink(_ track: Track, from position: Double) async throws -> TrackStream? {
        guard let api = app?.api else { return nil }
        let query = TrackStream.query(for: track, bitrate: app?.quality.bitrate, from: position)
        let answer = try await api.run { try await $0.getStream(path: .init(trackId: track.id), query: query).ok.body.json }
        return api.rebase(answer.link).map { TrackStream(url: $0, start: Double(answer.start ?? 0), grows: answer.delivery != "original") }
    }

    /// Load ahead: keep the next `loadAhead` songs on disk (Original quality only, see Prefetch).
    private func prefetchAhead() {
        // Shuffle picks the next song at random, so there's nothing to fetch ahead.
        guard app?.quality.bitrate == nil, let n = app?.settings.loadAhead, n > 0, var i = index else { prefetch.keep([], playing: current?.track.id); return }
        var wanted: [(id: String, url: () async -> URL?)] = []
        while wanted.count < n, let next = nextIndex(after: i), next != index {
            let track = queue[next].track
            if !wanted.contains(where: { $0.id == track.id }) {
                wanted.append((track.id, { [weak self] in try? await self?.fetchLink(track, 0)?.url }))
            }
            i = next
        }
        prefetch.keep(wanted, playing: current?.track.id)
    }

    /// The track's file on the phone: a download, or loaded ahead.
    private func file(for track: Track) -> URL? {
        app?.downloads.local(track.id) ?? (app?.quality.bitrate == nil ? prefetch.local(track.id) : nil)
    }

    private func stream(_ track: Track, from position: Double) async -> TrackStream? {
        if let f = file(for: track) { return TrackStream(url: f) }
        do {
            return try await fetchLink(track, position)
        } catch APIError.unreachable {
            // The server can't be reached; try the same track again shortly.
            self.error = "Can’t reach your Coral server. Retrying…"
            buffering = false
            let gen = generation
            Task { @MainActor in
                try? await Task.sleep(for: retryDelay)
                if gen == generation, error != nil, let i = index { load(i, at: startsAt ?? 0, play: wantsPlay, samePlay: samePlay) }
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
        if case .duration(let d) = e { made = d }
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
        case .timePos(let inStream):
            // Until mpv has the file, a position is from the stream before.
            if startsAt != nil, playing?.grows == true { return }
            let t = inStream + (playing?.start ?? 0)
            // MPV's PositionThrottle sends a few values a second, and every value until audio flows after a load or
            // seek. While waiting, small steps (a late value from the track before, a keyframe just before the
            // target) leave the seek bar where it is.
            if Date().timeIntervalSince(loadedAt) < 3, t - position > 5 { TrackTiming.mark("time-pos jumped \(position) → \(t) right after a track change") }
            if waiting, !paused, t > waitingFrom + 0.05 { position = t; waiting = false }
            heard(t)
            if !waiting || abs(t - position) >= 0.25 || t < position { position = t }
        case .duration(let d):
            // The length of a stream that grows is only what is made so far: the library's stays.
            let grows = playing?.grows == true
            if d > 0, !grows || current?.track.durationInSeconds ?? 0 <= 0 { duration = (playing?.start ?? 0) + d; updateNowPlaying(); updateLoaded() }
        case .buffering(let b):
            buffering = b
        case .loaded(let ranges):
            // Until mpv has the file, these are the last file's.
            guard startsAt == nil else { return }
            loadedRanges = ranges
            updateLoaded()
        case .idle(let i):
            idle = i
            // A seek to the end of a stream that grows: it can end before mpv has the next track, or just before it came.
            // A pause holds.
            if i, playing?.grows == true, startsAt == nil, !loaded.isEmpty, error == nil, let cur = index,
               let n = repeatMode == .one ? cur : nextIndex(after: cur) { return load(n, play: wantsPlay) }
            if i, loaded.count <= 1, let cur = index, !buffering {
                // Gapless off: nothing was appended, so start the next song now.
                if app?.settings.gapless == false, error == nil, let n = nextIndex(after: cur) { return load(n) }
                // Played past the end of the queue. Pause mpv too, so its pause state matches ours.
                endPlay()
                playing = nil
                clearLoaded()
                mpv.setPause(true)
                paused = true
                position = 0
                updateNowPlaying()
            }
        case .fileLoaded:
            buffering = false
            if let to = startsAt, !loaded.isEmpty {
                startsAt = nil; samePlay = false; idle = false
                // A seek that came after mpv got the link, which mpv refuses before the file is there.
                if to != givenStart { seekLoaded(to: to) }
            }
        case .endFile(let err):
            // Ranges after this are the next file's, also when they come before its `playlistPos`.
            loadedRanges = LoadedRanges()
            if let err {
                // Can't play: plain copy; the raw mpv error goes to the log only.
                error = "Can’t play this track. The file may be missing or damaged. Skipping to the next one…"
                canSkipError = true
                buffering = false
                startsAt = nil; samePlay = false
                Log.player.error("mpv end-file error: \(err, privacy: .public)")
                endPlay()
                if let t = current?.track {
                    couldNotPlay?(t)
                    PlayLog.add("can't play \(t.id) “\(t.title)” from \(playing.map { PlayLog.strip($0.url) } ?? "?"): \(err)")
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
                clearLoaded()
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
            setLoop()
            for _ in 0..<p { mpv.command(["playlist-remove", "0"]) }
            loaded = Array(loaded[p...])
            holdNowPlaying = true
            index = n
            loadedAt = Date()
            position = 0
            duration = Double(queue[n].track.durationInSeconds)
            loadedPart = nil
            updateLoaded()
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
