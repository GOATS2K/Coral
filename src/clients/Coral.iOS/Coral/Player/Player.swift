import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

/// The play queue and everything that reflects it: mpv, the lock screen and Control Center.
///
/// mpv's own playlist only ever holds the current track and the one after it, so gapless playback and
/// prefetching work while shuffle, repeat and queue edits stay here. `loaded` mirrors that playlist:
/// loaded[i] is the queue index of mpv playlist entry i.
@MainActor @Observable
final class Player {
    var queue: [QueueItem] = [] { didSet { if !mirroring { changed?(true) } } }
    var index: Int? { didSet { if !mirroring, index != oldValue { changed?(false); updateNowPlaying() } } }
    var source = ""
    /// Set by Play, Shuffle or a track tap on an album or playlist page; anything else that replaces the queue
    /// clears it. Play next and Add to queue leave it alone.
    var context: PlaybackContext? { didSet { if !mirroring, context != oldValue { changed?(false) } } }
    /// When someone last started or resumed playback on this iPhone (not mpv events, not a mirror). On joining the
    /// playback hub, local playback only takes over from another device if it started after that device's last report.
    private(set) var playedAt: Date?
    /// Counts what the user picks to play (a new queue, a track in Up next, a recommendation): an answer that comes
    /// after another pick is dropped (TrackShuffle).
    @ObservationIgnored private(set) var starts = 0
    var paused = true { didSet { if !mirroring, paused != oldValue { changed?(false); updateNowPlaying() } } }
    var buffering = false { didSet { if !mirroring, buffering != oldValue { updateNowPlaying() } } }
    /// After a load or a seek, until mpv's position actually moves: the audio hasn't started yet. Reported to the
    /// playback hub as not playing, so other devices' clocks don't run ahead by the load time (about 500 ms
    /// drift); the moment it moves, the real position is reported.
    var waiting = false { didSet { if !mirroring, waiting != oldValue { changed?(false); updateNowPlaying() } } }
    var waitingFrom = 0.0
    func wait(from p: Double) { waitingFrom = p; waiting = true }
    var position: Double = 0 { didSet { followMix() } }
    /// The tracklist of the playing mix.
    let mix = MixPlayback()
    var duration: Double = 0
    /// The part of the track mpv has loaded around the position, in seconds. Nil: not known, or another device plays.
    var loadedPart: ClosedRange<Double>?
    /// All mpv has loaded of the stream, as it last said.
    @ObservationIgnored var loadedRanges = LoadedRanges()
    var error: String?
    /// The error is about this one track (it can be skipped), not the connection.
    var canSkipError = false
    /// Shuffle reorders the queue itself, as Apple Music does: the tracks after the playing one get one random
    /// order, so each plays once, Up next shows what's really coming, and the queue still runs out (then stops,
    /// autoplays or wraps under Repeat All). Turning it off puts the original order back.
    var shuffle = false {
        didSet {
            guard shuffle != oldValue, !mirroring else { return }
            if send(HubCommand(kind: .SetShuffle, on: shuffle)) { return }
            if shuffle { shuffleUpcoming() } else { unshuffle() }
            changed?(false)
        }
    }
    /// The queue's order before shuffling, by item id.
    @ObservationIgnored var unshuffled: [UUID] = []
    /// Off → All → One. One loops the playing track (mpv's loop-file); Next still moves on.
    enum RepeatMode: String { case off = "Off", all = "All", one = "One" }
    var repeatMode = RepeatMode.off {
        didSet {
            guard !mirroring else { return }
            if send(HubCommand(kind: .SetRepeat, repeat: repeatMode.hub)) { return }
            setLoop()
            autoChanged()
            // What follows the track in mpv depends on repeat one there.
            if startsInside { refreshNext() }
            changed?(false)
        }
    }
    var repeatAll: Bool { repeatMode == .all }
    /// The tracks a swipe on the Now playing cover would go to: the one before and the one after the playing track
    /// (round the queue with Repeat All). What autoplay lined up counts; what it hasn't yet doesn't.
    var neighbours: (previous: QueueItem?, next: QueueItem?) {
        guard let i = index, queue.indices.contains(i) else { return (nil, nil) }
        let prev = i > 0 ? queue[i - 1] : repeatAll && queue.count > 1 ? queue.last : nil
        let next = i + 1 < queue.count ? queue[i + 1] : repeatAll && queue.count > 1 ? queue.first : nil
        return (prev, next)
    }
    func cycleRepeat() { repeatMode = switch repeatMode { case .off: .all; case .all: .one; case .one: .off } }
    /// When the queue runs out, keep playing down More like this. Remembered; off while repeat is on.
    var autoplay = UserDefaults.standard.object(forKey: "autoplay") as? Bool ?? true {
        didSet {
            guard !mirroring else { return }
            if send(HubCommand(kind: .SetAutoplay, on: autoplay)) { return }
            UserDefaults.standard.set(autoplay, forKey: "autoplay"); autoChanged()
            changed?(false)
        }
    }
    /// More like this: recommendations seeded from the last track the user queued, without the seed's
    /// album, duplicates or anything played this session.
    var recommendations: [Track] = []
    var recommendationsLoaded = false
    /// For each recommendation, the queued track it was recommended from: the seed whose list ranks it
    /// highest, the newest seed on a tie. Its plays are sent with that seed.
    var recommendationSeeds: [String: String] = [:]
    /// How many of `recommendations` the lists show; Show more adds 10, up to 90.
    /// A new seed set starts again at 10. Autoplay goes through the whole list either way.
    var recommendationsShown = 10
    static let recommendationsMax = 90
    /// The recommendations the lists show: the first `recommendationsShown`, and never cutting off the one playing.
    var shownRecommendations: ArraySlice<Track> {
        var n = recommendationsShown
        if let c = current, c.auto, let i = recommendations.firstIndex(where: { $0.id == c.track.id }) { n = max(n, i + 1) }
        return recommendations.prefix(n)
    }
    var canShowMore: Bool { recommendations.count > recommendationsShown && recommendationsShown < Self.recommendationsMax }
    /// Show more: the next 10. The tracks are already here (each seed's list holds up to 100), so no fetch.
    func showMoreRecommendations() {
        recommendationsShown = min(recommendationsShown + 10, Self.recommendationsMax)
    }

    var current: QueueItem? { index.flatMap { queue.indices.contains($0) ? queue[$0] : nil } }

    @ObservationIgnored let mpv = MPV()
    /// What `setupRemoteCommands` and `observeSession` added, removed in `deinit`.
    @ObservationIgnored var commandTargets: [CommandTarget] = []
    @ObservationIgnored var observers: [any NSObjectProtocol] = []
    let equalizer = Equalizer()
    @ObservationIgnored var loaded: [Int] = []
    @ObservationIgnored let prefetch = Prefetch()
    @ObservationIgnored var generation = 0
    /// What mpv was given for the current track, and for the one after it.
    @ObservationIgnored var playing: TrackStream?
    @ObservationIgnored var appended: TrackStream?
    /// How much of the current stream mpv has: its length so far, in seconds.
    @ObservationIgnored var made = 0.0
    @ObservationIgnored var idle = true
    /// What was last asked for: play (a track tap, Play) or pause. A load, its retry and the skip after a track that
    /// can't play follow it, so Pause holds while a track loads.
    @ObservationIgnored var wantsPlay = false
    /// Where the load under way starts, until mpv has the file. A seek before that moves it.
    @ObservationIgnored var startsAt: Double?
    /// The start mpv was given with the link.
    @ObservationIgnored var givenStart = 0.0
    /// The track being loaded goes on with its play: a seek loaded it again, or another device, which logged the play,
    /// played it before.
    @ObservationIgnored var samePlay = false
    /// The server's stream for a track that will play from this position. Tests set a fake.
    @ObservationIgnored var fetchLink: (Track, _ position: Double) async throws -> TrackStream? = { _, _ in nil }
    /// The wait before a track is tried again when the server can't be reached. Tests make it short.
    @ObservationIgnored var retryDelay = Duration.seconds(5)
    @ObservationIgnored var artworkImage: UIImage?
    /// The lock screen's artwork, made once per cover image.
    @ObservationIgnored var artwork: (image: UIImage, item: MPMediaItemArtwork)?
    /// What `updateNowPlaying` last wrote (nil info: cleared), so the same state is written once.
    @ObservationIgnored var published: Written?
    /// While a track change sets its state (index, position, buffering, waiting): one write when it is all set.
    @ObservationIgnored var holdNowPlaying = false
    static let log = Log.player
    struct Written: Equatable {
        let info: NowPlayingInfo?
        let image: ObjectIdentifier?
    }
    @ObservationIgnored weak var app: AppModel?
    /// The track More like this was seeded from, and every track played this session.
    @ObservationIgnored var seed: String?
    @ObservationIgnored var played: Set<String> = []
    @ObservationIgnored var seeding: Task<Void, Never>?

    // MARK: Play on

    /// Another device is playing: the controls send it commands instead of playing here, and `mirror` shows its
    /// state. Nil: this iPhone plays (RemoteControl sets it).
    var remote: ((HubCommand) -> Void)?
    var isRemote: Bool { remote != nil }
    /// True while `mirror` or `resume` apply another device's state: no commands, no reports.
    @ObservationIgnored var mirroring = false
    /// This iPhone's playback changed (`queue`: its queue did). RemoteControl reports it while this iPhone plays.
    @ObservationIgnored var changed: ((_ queue: Bool) -> Void)?
    /// A track couldn't play here; the player skips it on its own.
    @ObservationIgnored var couldNotPlay: ((Track) -> Void)?
    /// Silence that keeps Coral the Now Playing app while another device plays (task 374). RemoteControl decides when.
    @ObservationIgnored let silence: SilentSession
    /// The queue's item ids before shuffling, while shuffled.
    var unshuffledOrder: [UUID]? { shuffle && !unshuffled.isEmpty ? unshuffled : nil }

    /// The user's queue (autoplayed items left out) with each item's queue index: what Up next and the
    /// Queue page list.
    var queueRows: [(offset: Int, element: QueueItem)] {
        queue.enumerated().filter { !$0.element.auto }.map { ($0.offset, $0.element) }
    }
    /// The row in `queueRows` where Up next starts: the first of the user's items after the playing one, as
    /// desktop's `Player.UpNext`. The playing and played rows stay above it. Nil when nothing plays or nothing follows.
    var upNextStart: Int? {
        guard let i = index else { return nil }
        return queueRows.firstIndex { $0.offset > i }
    }
    /// Up next shows "This is the last track.": a track plays, nothing of the user's follows it and repeat is off.
    /// With repeat on, Up next stays empty: it never goes back to the first track.
    var isLastTrack: Bool {
        guard let i = index, repeatMode == .off else { return false }
        return !queue.dropFirst(i + 1).contains { !$0.auto }
    }

    /// The device another device's state came from, for the lock screen. Only shown while in remote mode.
    @ObservationIgnored var mirroredDevice: String?

    /// `silentOutput`: tests pass a fake; the app plays real silence.
    init(silentOutput: SilentOutput? = nil) {
        silence = SilentSession(output: silentOutput ?? AudioEngineSilence())
        mpv.onEvent = { [weak self] in self?.handle($0) }
        playSink = { [weak self] in self?.app.flatMap { app in app.api.map { APIPlaySink(api: $0, unsent: app.unsent) } } }
        fetchLink = { [weak self] in try await self?.serverLink($0, from: $1) }
        mix.find = { [weak self] in self?.app?.tracklists.playing($0) }
        let mpv = mpv
        equalizer.apply = { mpv.setAudioFilter($0) }
        mpv.setAudioFilter(equalizer.filter)
        try? AVAudioSession.sharedInstance().setCategory(.playback, mode: .default)
        setupRemoteCommands()
        observeSession()
    }

    // MARK: Plays

    /// The play heard on this iPhone: logged with its own id, and its listened seconds reported (PlayReport). Nil
    /// while another device plays, and for a track picked up part-way from another device (that device logged it).
    @ObservationIgnored var play: PlayReport?
    /// Ends when every report of the plays that ended has been answered. Sign-out waits for it before the server's
    /// session ends.
    @ObservationIgnored private(set) var reports: Task<Void, Never>?
    /// Where plays go. Nil (no server): nothing is logged. Tests set a fake.
    @ObservationIgnored var playSink: () -> PlaySink? = { nil }
    /// The play being reported, for tests.
    var playId: UUID? { play?.id }

    /// A track starts from its beginning (or loops under repeat one): ends the play before, logs a new one.
    func startPlay(_ item: QueueItem) {
        endPlay()
        guard let sink = playSink() else { return }
        play = PlayReport(item, sink: sink)
    }

    /// The play ends (another track, the end of the queue, another device took over): reports it and forgets it.
    func endPlay() {
        guard let play else { return }
        play.report()
        self.play = nil
        let (before, last) = (reports, play.last)
        reports = Task { await before?.value; await last.value }
    }

    // MARK: Public controls

    /// `position`: where the first track starts (a tune of a mix).
    func play(_ items: [QueueItem], at start: Int = 0, position: Double = 0, from source: String, context: PlaybackContext? = nil) {
        guard !items.isEmpty else { return }
        let start = items.indices.contains(start) ? start : 0
        starts += 1
        if send(HubCommand(kind: .PlayTracks, trackIds: items.map(\.track.id), startIndex: start,
                           context: Self.hubContext(context, source: source, playlist: items.first?.playlist))) {
            if position > 0 { seek(to: position) }
            return
        }
        playedAt = Date()
        similarRun = false
        queue = items
        self.source = source
        self.context = context
        unshuffled = []
        if shuffle {
            // Start from the chosen track, everything else in a random order after it.
            unshuffled = items.map(\.id)
            queue = [items[start]] + (items[..<start] + items[(start + 1)...]).shuffled()
        }
        load(shuffle ? 0 : start, at: position)
        reseed()
    }

    /// Where a queue starts when only some of its tracks can play. Counted by place, since a track can be there twice.
    /// The first track when the chosen one can't play or the index is outside the list.
    nonisolated static func start(at i: Int, in ids: [String], having: (String) -> Bool) -> Int {
        guard ids.indices.contains(i), having(ids[i]) else { return 0 }
        return ids[..<i].filter(having).count
    }

    /// `entries`: the playlist's entry of each track. `seedPlaylist`: the tracks are suggestions for that playlist. A radio's tracks were recommended from its first
    /// track; their plays are sent with it as the seed.
    func play(tracks: [Track], at start: Int = 0, position: Double = 0, from source: String, playlist: String? = nil, entries: [String]? = nil,
              context: PlaybackContext? = nil, seedPlaylist: String? = nil) {
        var tracks = tracks, start = start, entries = entries
        // Offline: only what's downloaded can play.
        if let app, app.reachability.offline {
            let picked = tracks.indices.contains(start) ? tracks[start] : nil
            if let picked, app.downloads.local(picked.id) == nil, tracks.count == 1 || start > 0 {
                return app.nav.toast = Toast(symbol: "icloud.slash", title: "\(picked.title) isn’t downloaded", detail: "It’ll play when you’re back online.")
            }
            start = Self.start(at: start, in: tracks.map(\.id)) { app.downloads.local($0) != nil }
            let here = tracks.indices.filter { app.downloads.local(tracks[$0].id) != nil }
            entries = entries.map { all in here.map { all[$0] } }
            tracks = here.map { tracks[$0] }
            guard !tracks.isEmpty else {
                return app.nav.toast = Toast(symbol: "icloud.slash", title: "Nothing here is downloaded", detail: "It’ll play when you’re back online.")
            }
        }
        let radioSeed = context?.kind == .radio ? context?.id : nil
        play(tracks.enumerated().map { i, t in
            var item = QueueItem(track: t, artwork: app?.catalog.artwork(t.album.id), playlist: playlist, entry: entries?[i])
            if let radioSeed, radioSeed != t.id { item.seedTrackId = radioSeed }
            item.seedPlaylistId = seedPlaylist
            return item
        }, at: start, position: position, from: source, context: context)
    }

    /// Track radio: the track, then up to 50 similar tracks (never two from one album in a row), from the server.
    /// Replaces the queue, plays the track first and turns shuffle off. Nothing is saved. Throws before touching
    /// the queue: `APIError.notFound` when nothing is similar yet, anything else when the server can't.
    func startRadio(_ track: Track) async throws {
        guard let api = app?.api else { throw APIError.unreachable }
        let tracks = try await api.run { try await $0.radioForTrack(path: .init(trackId: track.id)).ok.body.json }
        // Signed out while it loaded: nothing plays.
        guard app?.api === api else { throw CancellationError() }
        Log.player.info("Radio from \(track.title, privacy: .public): \(tracks.count, privacy: .public) tracks")
        try playRadio(tracks, for: track)
    }

    /// Plays a radio the server returned: its first track (the seed) first, in order. Empty: `APIError.notFound`.
    func playRadio(_ tracks: [Track], for track: Track) throws {
        guard !tracks.isEmpty else { throw APIError.notFound("No recommendations for this track.") }
        shuffle = false
        play(tracks: tracks, at: 0, from: Self.radioName(track), context: .radio(track.id))
    }

    /// "Playing from" for a radio.
    static func radioName(_ track: Track) -> String { "\(track.title) radio" }

    /// A tapped recommendation plays now as if autoplay had picked it. It never joins the queue, the playback context
    /// stays, and the interrupted track has already counted as played. Next then plays the next More like this track
    /// (`similarRun`); Up next waits until the user picks from it or More like this runs out.
    func playRecommendation(_ track: Track) {
        starts += 1
        if send(HubCommand(kind: .PlayInterlude, trackIds: [track.id])) { return }
        playedAt = Date()
        var item = QueueItem(track: track, artwork: app?.catalog.artwork(track.album.id), auto: true)
        item.seedTrackId = recommendationSeeds[track.id] ?? current?.track.id
        item.picked = true
        guard let i = index else {
            return play([QueueItem(track: track, artwork: item.artwork, seedTrackId: item.seedTrackId)], from: "Recommendations")
        }
        // Anything autoplay had lined up after the current track gives way to it.
        dropPendingAuto()
        similarRun = true
        queue.insert(item, at: i + 1)
        load(i + 1)
    }

    /// Playing through More like this after a tap: each track is followed by the next recommendation, ahead of Up
    /// next. Ends when the user plays or picks something of theirs, turns repeat on, or the recommendations run out.
    @ObservationIgnored var similarRun = false

    func jump(to i: Int) {
        guard queue.indices.contains(i) else { return }
        starts += 1
        if send(HubCommand(kind: .JumpTo, itemId: queue[i].id.hub)) { return }
        playedAt = Date()
        // Picked from Up next: the More like this run is over, and what it lined up goes.
        if !queue[i].auto, similarRun {
            similarRun = false
            let id = queue[i].id
            dropPendingAuto()
            guard let j = queue.firstIndex(where: { $0.id == id }) else { return }
            return load(j)
        }
        load(i)
    }

    /// Adds a track to the end of the queue, ahead of anything autoplay lined up.
    @discardableResult
    func enqueue(_ track: Track) -> UUID {
        if send(HubCommand(kind: .AddToQueue, trackIds: [track.id])) { return UUID() }
        dropPendingAuto()
        let item = QueueItem(track: track, artwork: app?.catalog.artwork(track.album.id))
        defer { reseed() }
        queue.append(item)
        recommendations.removeAll { $0.id == track.id }
        // If it is now the next track, give mpv the chance to preload it.
        if let i = index, i == queue.count - 2 { refreshNext() }
        return item.id
    }

    /// The added notice's Undo: takes an added track back out (not the one playing).
    func removeItem(_ id: UUID) {
        if send(HubCommand(kind: .Remove, itemIds: [id.hub])) { return }
        guard let i = queue.firstIndex(where: { $0.id == id }), i != index else { return }
        remove(atOffsets: [i])
        reseed()
    }

    /// Play next from a More like this row's ···: right after the playing track.
    @discardableResult
    func playNext(_ track: Track) -> UUID {
        if send(HubCommand(kind: .PlayNext, trackIds: [track.id])) { return UUID() }
        // The user chose what plays next: the More like this run ends there.
        similarRun = false
        dropPendingAuto()
        let item = QueueItem(track: track, artwork: app?.catalog.artwork(track.album.id))
        defer { refreshNext(); reseed() }
        if let i = index { queue.insert(item, at: i + 1) } else { queue.append(item) }
        recommendations.removeAll { $0.id == track.id }
        return item.id
    }

    /// Swipe a recommendation away so autoplay skips it.
    func skipRecommendation(_ track: Track) {
        recommendations.removeAll { $0.id == track.id }
        if isRemote {
            if let last = queue.last, last.auto, last.track.id == track.id, last.id != current?.id {
                _ = send(HubCommand(kind: .Remove, itemIds: [last.id.hub]))
            }
            return
        }
        if let i = index, let n = queue.indices.last, n > i, queue[n].auto, queue[n].track.id == track.id {
            queue.removeLast()
            loaded = loaded.filter { $0 != n }
            refreshNext()
            lineUpAuto()
        }
    }

    /// A track hidden from recommendations leaves More like this and every autoplay item after the playing
    /// one (on the other device too with Play on). The playing item and the user's own items stay.
    func dropRecommendation(_ trackId: String) {
        recommendations.removeAll { $0.id == trackId }
        guard let i = index else { return }
        let pending = queue.indices.filter { $0 > i && queue[$0].auto && queue[$0].track.id == trackId }
        guard !pending.isEmpty else { return }
        remove(atOffsets: IndexSet(pending))
        lineUpAuto()
    }

    #if DEBUG
    /// Tests: More like this without the server.
    func setRecommendationsForTesting(_ tracks: [Track], seeds: [String: String] = [:]) {
        recommendations = tracks; recommendationSeeds = seeds; recommendationsLoaded = true
    }
    #endif

    // MARK: Queue edits: the playing song stays put; what mpv plays next is rebuilt afterwards.

    /// Removes songs from the queue. The playing song can't be removed.
    func remove(atOffsets offsets: IndexSet) {
        let removing = offsets.filter { $0 != index && queue.indices.contains($0) }
        guard !removing.isEmpty else { return }
        if send(HubCommand(kind: .Remove, itemIds: removing.map { queue[$0].id.hub })) { return }
        editQueue { $0.remove(atOffsets: IndexSet(removing)) }
    }

    /// Moves within the user's queue (the lists show it without autoplayed tracks): offsets count queued tracks
    /// only, and autoplayed tracks keep their places.
    func move(fromOffsets source: IndexSet, toOffset destination: Int) {
        if isRemote {
            var mine = queue.filter { !$0.auto }
            guard let moving = source.first.flatMap({ mine.indices.contains($0) ? mine[$0].id : nil }) else { return }
            mine.move(fromOffsets: source, toOffset: destination)
            guard let p = mine.firstIndex(where: { $0.id == moving }) else { return }
            _ = send(HubCommand(kind: .Move, itemId: moving.hub, afterItemId: p == 0 ? nil : mine[p - 1].id.hub))
            return
        }
        editQueue { q in
            let slots = q.indices.filter { !q[$0].auto }
            var mine = slots.map { q[$0] }
            mine.move(fromOffsets: source, toOffset: destination)
            for (slot, item) in zip(slots, mine) { q[slot] = item }
        }
        reseed()
    }

    /// Clear (as on the web): keeps only the song that's playing. Autoplay lines up again after it.
    func clearQueue() {
        guard let current else { return }
        if isRemote {
            let rest = queue.filter { $0.id != current.id }.map(\.id.hub)
            if !rest.isEmpty { _ = send(HubCommand(kind: .Remove, itemIds: rest)) }
            return
        }
        editQueue { $0 = [current] }
        reseed()
    }

    func editQueue(_ edit: (inout [QueueItem]) -> Void) {
        let playing = current?.id
        edit(&queue)
        index = playing.flatMap { id in queue.firstIndex { $0.id == id } }
        guard let i = index, !loaded.isEmpty else { return }
        loaded = [i]
        refreshNext()
    }

    func toggle() { setPaused(!paused) }

    func setPaused(_ p: Bool) {
        guard let i = index, current != nil else { return }
        if send(HubCommand(kind: p ? .Pause : .Play)) { return }
        wantsPlay = !p
        // `loaded` is empty until mpv has the track.
        let linking = loaded.isEmpty
        if !p {
            playedAt = Date()
            let loading = buffering && error == nil
            if !loading, idle || linking { return load(i, at: startsAt ?? 0, samePlay: samePlay) }
        }
        // No sound yet: mpv may have no change to report.
        if linking || waiting { paused = p }
        // Play while the link loads: `load` starts mpv. Until then mpv still holds the track before.
        if p || !linking { mpv.setPause(p) }
    }

    func next() {
        TrackTiming.mark("next", reset: true)
        if let tune = mixSteps?.next(from: position) { return seek(to: Double(tune.start)) }
        if send(HubCommand(kind: .Next)) { return }
        guard let i = index, let n = nextIndex(after: i) else { return }
        load(n)
    }

    /// `restart`: past 3 s in, Previous starts the track again (the button and the lock screen). A swipe on the
    /// cover always goes to the track before.
    func previous(restart: Bool = true) {
        TrackTiming.mark("previous: index \(index.map(String.init) ?? "nil") of \(queue.count), position \(position), auto \(current?.auto ?? false)", reset: true)
        if let tune = mixSteps?.previous(from: position, restart: restart) { return seek(to: Double(tune.start)) }
        if send(HubCommand(kind: .Previous)) { return }
        guard let i = index else { return }
        // Only restart a track that has really played 3 s; a late time-pos from the track before
        // (or an HLS offset) can make `position` read high right after a change.
        if restart, position > 3, Date().timeIntervalSince(loadedAt) > 3 { return seek(to: 0) }
        if i > 0 { load(i - 1) } else if repeatAll { load(queue.count - 1) } else { seek(to: 0) }
    }

    func seek(to seconds: Double) {
        position = seconds
        if send(HubCommand(kind: .Seek, positionMs: HubPosition.ms(seconds))) { return }
        defer { changed?(false) }
        play?.jumped()
        wait(from: seconds)
        // mpv has no file yet (or none any more): the load starts there.
        if startsAt != nil || idle { startsAt = seconds } else { seekLoaded(to: seconds) }
        updateNowPlaying()
    }

    /// When the playing track last changed.
    @ObservationIgnored var loadedAt = Date.distantPast

    @ObservationIgnored var reshuffling = true
    func withoutReshuffle(_ f: () -> Void) { reshuffling = false; f(); reshuffling = true }

    #if DEBUG
    /// Tests: the info the lock screen was last given (nil: cleared or never written), and how many writes.
    var publishedNowPlaying: NowPlayingInfo? { published?.info }
    @ObservationIgnored var nowPlayingWrites = 0
    /// Tests: the artwork object the lock screen was last given.
    var publishedArtwork: MPMediaItemArtwork? { published?.info == nil ? nil : artwork?.item }
    #endif

    /// Only previews and tests let a `Player` go; the app's lives as long as the app. The `MPV` goes with it.
    isolated deinit {
        for t in commandTargets { t.command.removeTarget(t.token) }
        observers.forEach(NotificationCenter.default.removeObserver)
    }
}
