import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

struct QueueItem: Identifiable, Hashable {
    /// Also the item's id on the playback hub, so every device names the same entry the same way.
    var id = UUID()
    let track: Track
    let artwork: Artwork?
    /// Played by autoplay from More like this, not queued by the user: the lists leave it out of the queue.
    var auto = false
    /// The user playlist it was played from: plays are logged against it.
    var playlist: String? = nil
    /// The track it was recommended from (a More like this tap, autoplay or a radio), sent with its play.
    var seedTrackId: String? = nil
    /// The playlist it was suggested for (playlist recommendations), sent with its play. Stays on this iPhone.
    var seedPlaylistId: String? = nil
    /// Tapped in More like this: the hub lists it as queued. Other auto items are autoplay's.
    var picked = false
}

/// The album or playlist page the queue was started from. On that page Play becomes Pause.
struct PlaybackContext: Equatable {
    enum Kind { case album, playlist, artist, radio, favourites, tracks }
    let kind: Kind
    let id: String
    static func album(_ id: some CustomStringConvertible) -> Self { .init(kind: .album, id: id.description) }
    static func playlist(_ id: some CustomStringConvertible) -> Self { .init(kind: .playlist, id: id.description) }
    /// The artist page's Play and its Most played rows.
    static func artist(_ id: some CustomStringConvertible) -> Self { .init(kind: .artist, id: id.description) }
    /// Track radio, by its seed track. It has no page, so no page's Play turns into Pause.
    static func radio(_ trackId: some CustomStringConvertible) -> Self { .init(kind: .radio, id: trackId.description) }
    /// The Favourites and Tracks pages: one each, so no id.
    static let favourites = Self(kind: .favourites, id: "")
    static let tracks = Self(kind: .tracks, id: "")
}

/// The play queue and everything that reflects it: mpv, the lock screen and Control Center.
///
/// mpv's own playlist only ever holds the current track and the one after it, so gapless playback and
/// prefetching work while shuffle, repeat and queue edits stay here. `loaded` mirrors that playlist:
/// loaded[i] is the queue index of mpv playlist entry i.
@MainActor @Observable
final class Player {
    private(set) var queue: [QueueItem] = [] { didSet { if !mirroring { changed?(true) } } }
    private(set) var index: Int? { didSet { if !mirroring, index != oldValue { changed?(false); updateNowPlaying() } } }
    private(set) var source = ""
    /// Set by Play, Shuffle or a track tap on an album or playlist page; anything else that replaces the queue
    /// clears it. Play next and Add to queue leave it alone.
    private(set) var context: PlaybackContext? { didSet { if !mirroring, context != oldValue { changed?(false) } } }
    /// When someone last started or resumed playback on this iPhone (not mpv events, not a mirror). On joining the
    /// playback hub, local playback only takes over from another device if it started after that device's last report.
    private(set) var playedAt: Date?
    private(set) var paused = true { didSet { if !mirroring, paused != oldValue { changed?(false); updateNowPlaying() } } }
    private(set) var buffering = false { didSet { if !mirroring, buffering != oldValue { updateNowPlaying() } } }
    /// After a load or a seek, until mpv's position actually moves: the audio hasn't started yet. Reported to the
    /// playback hub as not playing, so other devices' clocks don't run ahead by the load time (about 500 ms
    /// drift); the moment it moves, the real position is reported.
    private(set) var waiting = false { didSet { if !mirroring, waiting != oldValue { changed?(false); updateNowPlaying() } } }
    private var waitingFrom = 0.0
    private func wait(from p: Double) { waitingFrom = p; waiting = true }
    private(set) var position: Double = 0
    private(set) var duration: Double = 0
    private(set) var error: String?
    /// The error is about this one track (it can be skipped), not the connection.
    private(set) var canSkipError = false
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
    @ObservationIgnored private var unshuffled: [UUID] = []
    /// Off → All → One. One loops the playing track (mpv's loop-file); Next still moves on.
    enum RepeatMode: String { case off = "Off", all = "All", one = "One" }
    var repeatMode = RepeatMode.off {
        didSet {
            guard !mirroring else { return }
            if send(HubCommand(kind: .SetRepeat, repeat: repeatMode.hub)) { return }
            mpv.command(["set", "loop-file", repeatMode == .one ? "inf" : "no"])
            autoChanged()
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
    private(set) var recommendations: [Track] = []
    private(set) var recommendationsLoaded = false
    /// For each recommendation, the queued track it was recommended from (task 324): the seed whose list ranks it
    /// highest, the newest seed on a tie. Its plays are sent with that seed.
    private(set) var recommendationSeeds: [String: String] = [:]
    /// How many of `recommendations` the lists show; Show more adds 10, up to 90.
    /// A new seed set starts again at 10. Autoplay goes through the whole list either way.
    private(set) var recommendationsShown = 10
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

    @ObservationIgnored private let mpv = MPV()
    /// What `setupRemoteCommands` and `observeSession` added, removed in `deinit`.
    @ObservationIgnored private var commandTargets: [CommandTarget] = []
    @ObservationIgnored private var observers: [any NSObjectProtocol] = []
    let equalizer = Equalizer()
    @ObservationIgnored private var loaded: [Int] = []
    @ObservationIgnored private let prefetch = Prefetch()
    @ObservationIgnored private var generation = 0
    /// The URL mpv was given for the current track (for PlayLog).
    @ObservationIgnored private var playing: URL?
    @ObservationIgnored private var appended: URL?
    @ObservationIgnored private var idle = true
    @ObservationIgnored private var artworkImage: UIImage?
    /// The lock screen's artwork, made once per cover image.
    @ObservationIgnored private var artwork: (image: UIImage, item: MPMediaItemArtwork)?
    /// What `updateNowPlaying` last wrote (nil info: cleared), so the same state is written once.
    @ObservationIgnored private var published: Written?
    /// While a track change sets its state (index, position, buffering, waiting): one write when it is all set.
    @ObservationIgnored private var holdNowPlaying = false
    private static let log = Log.player
    private struct Written: Equatable {
        let info: NowPlayingInfo?
        let image: ObjectIdentifier?
    }
    @ObservationIgnored weak var app: AppModel?
    /// The track More like this was seeded from, and every track played this session.
    @ObservationIgnored private var seed: String?
    @ObservationIgnored private var played: Set<String> = []
    @ObservationIgnored private var seeding: Task<Void, Never>?

    // MARK: Play on

    /// Another device is playing: the controls send it commands instead of playing here, and `mirror` shows its
    /// state. Nil: this iPhone plays (RemoteControl sets it).
    var remote: ((HubCommand) -> Void)?
    var isRemote: Bool { remote != nil }
    /// True while `mirror` or `resume` apply another device's state: no commands, no reports.
    @ObservationIgnored private(set) var mirroring = false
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
        return !queue[(i + 1)...].contains { !$0.auto }
    }

    /// Sends a control to the playing device. False when this iPhone plays (the caller carries on locally).
    private func send(_ command: HubCommand) -> Bool {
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

    /// The device another device's state came from, for the lock screen. Only shown while in remote mode.
    @ObservationIgnored private var mirroredDevice: String?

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
        if trackChanged || artworkChanged, let item = current { loadArtwork(item) } else { updateNowPlaying() }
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
            load(i, at: s.position, play: s.playing)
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

    /// `silentOutput`: tests pass a fake; the app plays real silence.
    init(silentOutput: SilentOutput? = nil) {
        silence = SilentSession(output: silentOutput ?? AudioEngineSilence())
        mpv.onEvent = { [weak self] in self?.handle($0) }
        playSink = { [weak self] in self?.app?.api.map(APIPlaySink.init) }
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
    @ObservationIgnored private var play: PlayReport?
    /// Where plays go. Nil (no server): nothing is logged. Tests set a fake.
    @ObservationIgnored var playSink: () -> PlaySink? = { nil }
    /// The play being reported, for tests.
    var playId: UUID? { play?.id }

    /// A track starts from its beginning (or loops under repeat one): ends the play before, logs a new one.
    private func startPlay(_ item: QueueItem) {
        endPlay()
        guard let sink = playSink() else { return }
        play = PlayReport(item, sink: sink)
    }

    /// The play ends (another track, the end of the queue, another device took over): reports it and forgets it.
    private func endPlay() {
        play?.report()
        play = nil
    }

    // MARK: Public controls

    func play(_ items: [QueueItem], at start: Int = 0, from source: String, context: PlaybackContext? = nil) {
        guard !items.isEmpty else { return }
        if send(HubCommand(kind: .PlayTracks, trackIds: items.map(\.track.id), startIndex: start,
                           context: Self.hubContext(context, source: source, playlist: items.first?.playlist))) { return }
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
        load(shuffle ? 0 : start)
        reseed()
    }

    /// `seedPlaylist`: the tracks are suggestions for that playlist. A radio's tracks were recommended from its first
    /// track; their plays are sent with it as the seed.
    func play(tracks: [Track], at start: Int = 0, from source: String, playlist: String? = nil, context: PlaybackContext? = nil,
              seedPlaylist: String? = nil) {
        var tracks = tracks, start = start
        // Offline: only what's downloaded can play.
        if let app, app.offline {
            let picked = tracks.indices.contains(start) ? tracks[start] : nil
            if let picked, app.downloads.local(picked.id) == nil, tracks.count == 1 || start > 0 {
                return app.toast = Toast(symbol: "icloud.slash", title: "\(picked.title) isn’t downloaded", detail: "It’ll play when you’re back online.")
            }
            tracks = tracks.filter { app.downloads.local($0.id) != nil }
            guard !tracks.isEmpty else {
                return app.toast = Toast(symbol: "icloud.slash", title: "Nothing here is downloaded", detail: "It’ll play when you’re back online.")
            }
            start = picked.flatMap { p in tracks.firstIndex { $0.id == p.id } } ?? 0
        }
        let radioSeed = context?.kind == .radio ? context?.id : nil
        play(tracks.map { t in
            var item = QueueItem(track: t, artwork: app?.artwork(t.album.id), playlist: playlist)
            if let radioSeed, radioSeed != t.id { item.seedTrackId = radioSeed }
            item.seedPlaylistId = seedPlaylist
            return item
        }, at: start, from: source, context: context)
    }

    /// Track radio: the track, then up to 50 similar tracks (never two from one album in a row), from the server.
    /// Replaces the queue, plays the track first and turns shuffle off. Nothing is saved. Throws before touching
    /// the queue: `APIError.notFound` when nothing is similar yet, anything else when the server can't.
    func startRadio(_ track: Track) async throws {
        guard let api = app?.api else { throw APIError.unreachable }
        let tracks = try await api.run { try await $0.radioForTrack(path: .init(trackId: track.id)).ok.body.json }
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
        if send(HubCommand(kind: .PlayInterlude, trackIds: [track.id])) { return }
        playedAt = Date()
        var item = QueueItem(track: track, artwork: app?.artwork(track.album.id), auto: true)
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
    @ObservationIgnored private var similarRun = false

    func jump(to i: Int) {
        guard queue.indices.contains(i) else { return }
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
        let item = QueueItem(track: track, artwork: app?.artwork(track.album.id))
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
        let item = QueueItem(track: track, artwork: app?.artwork(track.album.id))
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

    private func editQueue(_ edit: (inout [QueueItem]) -> Void) {
        let playing = current?.id
        edit(&queue)
        index = playing.flatMap { id in queue.firstIndex { $0.id == id } }
        guard let i = index, !loaded.isEmpty else { return }
        loaded = [i]
        refreshNext()
    }

    func toggle() {
        guard current != nil else { return }
        if send(HubCommand(kind: paused ? .Play : .Pause)) { return }
        if paused { playedAt = Date() }
        if idle, let i = index { return load(i) }
        mpv.setPause(!paused)
    }

    func setPaused(_ p: Bool) {
        guard current != nil else { return }
        if send(HubCommand(kind: p ? .Pause : .Play)) { return }
        if !p { playedAt = Date() }
        if !p, idle, let i = index { return load(i) }
        mpv.setPause(p)
    }

    func next() {
        TrackTiming.mark("next", reset: true)
        if send(HubCommand(kind: .Next)) { return }
        guard let i = index, let n = nextIndex(after: i) else { return }
        load(n)
    }

    /// `restart`: past 3 s in, Previous starts the track again (the button and the lock screen). A swipe on the
    /// cover always goes to the track before.
    func previous(restart: Bool = true) {
        TrackTiming.mark("previous: index \(index.map(String.init) ?? "nil") of \(queue.count), position \(position), auto \(current?.auto ?? false)", reset: true)
        if send(HubCommand(kind: .Previous)) { return }
        guard let i = index else { return }
        // Only restart a track that has really played 3 s; a late time-pos from the track before
        // (or an HLS offset) can make `position` read high right after a change.
        if restart, position > 3, Date().timeIntervalSince(loadedAt) > 3 { return seek(to: 0) }
        if i > 0 { load(i - 1) } else if repeatAll { load(queue.count - 1) } else { seek(to: 0) }
    }

    func seek(to seconds: Double) {
        position = seconds
        if send(HubCommand(kind: .Seek, positionMs: Int(seconds * 1000))) { return }
        defer { changed?(false) }
        play?.jumped()
        wait(from: seconds)
        mpv.expect(from: seconds)
        mpv.command(["seek", String(seconds), "absolute"])
        updateNowPlaying()
    }

    // MARK: Queue → mpv

    private func nextIndex(after i: Int) -> Int? {
        if i + 1 < queue.count { return i + 1 }
        return repeatAll ? 0 : nil
    }

    /// When the playing track last changed.
    @ObservationIgnored private var loadedAt = Date.distantPast

    private func load(_ i: Int, at start: Double = 0, play: Bool = true) {
        // Another track, or the same one again: the play before ends here.
        endPlay()
        loadedAt = Date()
        TrackTiming.mark("load start \(i): \(queue[i].track.title)")
        defer { TrackTiming.mark("load end") }
        generation += 1
        let gen = generation
        holdNowPlaying = true
        index = i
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
            await Task.detached { try? AVAudioSession.sharedInstance().setActive(true) }.value
            guard let url = await streamURL(item.track), gen == generation else { return }
            playing = url
            TrackTiming.mark("mpv loadfile")
            mpv.expect(from: start)
            // TakeOver: carry on where the other device was.
            mpv.command(["loadfile", url.absoluteString, "replace"] + (start > 0 ? ["-1", "start=\(start)"] : []))
            mpv.setPause(!play)
            // mpv reports pause only when it changes; after a failed track or the end of the queue it may already
            // be unpaused, so the state is set here rather than waiting for an event that won't come.
            paused = !play
            loaded = [i]
            appendNext(gen)
            prefetchAhead()
        }
        app?.remember(item.track)
        played.insert(item.track.id)
        lineUpAuto()
        // A track picked up part-way from another device was logged there.
        if start == 0 { startPlay(item) }
    }

    /// Queue up the following track in mpv so it starts gaplessly.
    private func appendNext(_ gen: Int) {
        guard app?.gapless != false, let i = index, let n = nextIndex(after: i) else { return }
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

    @ObservationIgnored private var reshuffling = true
    private func withoutReshuffle(_ f: () -> Void) { reshuffling = false; f(); reshuffling = true }

    /// Shuffle turned on: the user's tracks after the playing one, in a random order.
    private func shuffleUpcoming() {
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
    private func unshuffle() {
        guard !unshuffled.isEmpty else { return refreshNext() }
        let rank = Dictionary(uniqueKeysWithValues: unshuffled.enumerated().map { ($1, $0) })
        dropPendingAuto()
        editQueue { q in
            // Tracks added while shuffled keep their order, after the rest.
            q = q.filter { !$0.auto }.enumerated().sorted { (rank[$0.element.id] ?? Int.max, $0.offset) < (rank[$1.element.id] ?? Int.max, $1.offset) }.map(\.element)
        }
        unshuffled = []
        reseed()
    }

    /// Shuffle, repeat or the queue changed: replace whatever mpv was going to play next.
    private func refreshNext() {
        guard let i = index, !loaded.isEmpty else { return }
        generation += 1
        mpv.command(["playlist-clear"]) // keeps the playing entry
        loaded = [i]
        appendNext(generation)
        prefetchAhead()
    }

    /// The server's link for a track at the current quality.
    private func link(_ track: Track) async throws -> URL? {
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
        guard app?.quality.bitrate == nil, let n = app?.loadAhead, n > 0, var i = index else { prefetch.keep([], playing: current?.track.id); return }
        var wanted: [(id: String, url: () async -> URL?)] = []
        while wanted.count < n, let next = nextIndex(after: i), next != index {
            let track = queue[next].track
            if !wanted.contains(where: { $0.id == track.id }) {
                wanted.append((track.id, { [weak self] in try? await self?.link(track) }))
            }
            i = next
        }
        prefetch.keep(wanted, playing: current?.track.id)
    }

    private func streamURL(_ track: Track) async -> URL? {
        if let f = app?.downloads.local(track.id) { return f }
        if app?.quality.bitrate == nil, let f = prefetch.local(track.id) { return f }
        do {
            return try await link(track)
        } catch APIError.unreachable {
            // The server can't be reached; try the same track again shortly.
            self.error = "Can’t reach your Coral server. Retrying…"
            buffering = false
            let gen = generation
            Task { @MainActor in
                try? await Task.sleep(for: .seconds(5))
                if gen == generation, error != nil, let i = index { load(i) }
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

    private func handle(_ e: MPV.Event) {
        if isRemote {
            // Another device plays; mpv was halted and its late events mustn't touch the state shown.
            if case .idle(let i) = e { idle = i }
            return
        }
        switch e {
        case .pause(let p):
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
                if app?.gapless == false, error == nil, let n = nextIndex(after: cur) { return load(n) }
                // Played past the end of the queue. Pause mpv too, so its pause state matches ours.
                endPlay()
                mpv.setPause(true)
                paused = true
                position = 0
                updateNowPlaying()
            }
        case .fileLoaded:
            buffering = false
        case .endFile(let err):
            if let err {
                // Can't play: plain copy; the raw mpv error goes to the log only.
                error = "Can’t play this track. The file may be missing or damaged. Skipping to the next one…"
                canSkipError = true
                buffering = false
                Log.player.error("mpv end-file error: \(err, privacy: .public)")
                endPlay()
                if let i = index {
                    let t = queue[i].track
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
                    guard let self, gen == generation, canSkipError else { return }
                    next()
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
            app?.remember(queue[n].track)
            played.insert(queue[n].track.id)
            lineUpAuto()
            startPlay(queue[n])
            appendNext(generation)
        }
    }

    /// Counts a position from mpv toward the play's listened time. Until audio flows after a load or seek
    /// (`waiting`), positions are only starting points.
    private func heard(_ t: Double) {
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

    // MARK: Autoplay

    private var autoOn: Bool { autoplay && repeatMode == .off }

    /// Re-seeds More like this from the last track the user queued, when that changed.
    private func reseed() {
        // More like this is about the whole queue: the last 10 tracks the user queued.
        var seen: Set<String> = []
        let seeds = queue.filter { !$0.auto }.map(\.track).reversed().filter { seen.insert($0.id).inserted }.prefix(10)
        let key = seeds.map(\.id).joined(separator: ",")
        guard !seeds.isEmpty, key != seed else { return lineUpAuto() }
        seed = key
        recommendationsShown = 10
        seeding?.cancel()
        let queued = Set(queue.filter { !$0.auto }.map(\.track.id))
        seeding = Task { [weak self] in
            guard let self, let api = self.app?.api else { return }
            let bySeed = await withTaskGroup(of: (String, [Track]).self) { group in
                for t in seeds {
                    group.addTask {
                        let recs = (try? await api.run { try await $0.recommendationsForTrack(path: .init(trackId: t.id)).ok.body.json }) ?? []
                        return (t.id, Track.moreLikeThis(recs, for: t))
                    }
                }
                var bySeed: [String: [Track]] = [:]
                for await (id, list) in group { bySeed[id] = list }
                return bySeed
            }
            guard !Task.isCancelled, self.seed == key else { return }
            let lists = seeds.compactMap { bySeed[$0.id] }
            self.recommendationSeeds = Self.bestSeeds(seeds.filter { bySeed[$0.id] != nil }.map(\.id), lists)
            // The shared tracks first, then the rest of every seed's recommendations, ranked the same
            // way (how many seeds have it, then summed rank), without duplicates, up to 90.
            var ranked = Track.shared(lists)
            var ids = Set(ranked.map(\.id))
            for t in Track.ranked(lists) where ids.insert(t.id).inserted { ranked.append(t) }
            let merged = Array(ranked.filter { !queued.contains($0.id) && (!self.played.contains($0.id) || $0.id == self.current?.track.id) }
                .prefix(Self.recommendationsMax))
            Log.player.info("More like this from \(seeds.count, privacy: .public) tracks: \(lists.map(\.count), privacy: .public) → \(merged.count, privacy: .public)")
            self.recommendations = merged
            self.recommendationsLoaded = true
            self.lineUpAuto()
        }
    }

    /// On the last queued track (or an autoplayed one), put the next recommendation after it so it plays (and
    /// preloads) like any other next track. When the list runs out, seed again from the track that's playing.
    private func lineUpAuto() {
        if similarRun { return lineUpSimilar() }
        guard !isRemote, autoOn, let i = index, i == queue.count - 1 else { return }
        if let t = recommendations.first(where: { !played.contains($0.id) && $0.id != queue[i].track.id }) {
            var item = QueueItem(track: t, artwork: app?.artwork(t.album.id), auto: true)
            item.seedTrackId = recommendationSeeds[t.id]
            queue.append(item)
            if !loaded.isEmpty { refreshNext() }
        } else if recommendationsLoaded, seed != queue[i].track.id {
            // Ran out: more like what's playing now.
            let now = queue[i].track
            seed = now.id
            seeding = Task { [weak self] in
                guard let self, let api = self.app?.api else { return }
                let recs = (try? await api.run { try await $0.recommendationsForTrack(path: .init(trackId: now.id)).ok.body.json }) ?? []
                guard !Task.isCancelled, self.seed == now.id else { return }
                let fresh = Track.moreLikeThis(recs, for: now).filter { r in !self.played.contains(r.id) && !self.recommendations.contains { $0.id == r.id } }
                guard !fresh.isEmpty else { return }
                for r in fresh { self.recommendationSeeds[r.id] = now.id }
                self.recommendations += fresh
                self.lineUpAuto()
            }
        }
    }

    /// During a More like this run: put the next recommendation right after the playing track, ahead of Up next, so
    /// it plays (and preloads) next. With none left, or repeat on, the run ends and Up next carries on.
    private func lineUpSimilar() {
        guard !isRemote, let i = index else { return }
        guard repeatMode == .off else { similarRun = false; dropPendingAuto(); return refreshNext() }
        guard queue[i].auto else { similarRun = false; return lineUpAuto() }
        if i + 1 < queue.count, queue[i + 1].auto { return }
        let lined = Set(queue.map(\.track.id))
        guard let t = recommendations.first(where: { !played.contains($0.id) && !lined.contains($0.id) }) else {
            // Still loading: the next call lines one up.
            if recommendationsLoaded { similarRun = false; lineUpAuto() }
            return
        }
        var item = QueueItem(track: t, artwork: app?.artwork(t.album.id), auto: true)
        item.seedTrackId = recommendationSeeds[t.id]
        queue.insert(item, at: i + 1)
        refreshNext()
    }

    /// Which seed each recommendation came from: the one whose list ranks it highest. `seeds` and `lists` go
    /// together, newest seed first, so a tie goes to the newest.
    static func bestSeeds(_ seeds: [String], _ lists: [[Track]]) -> [String: String] {
        var best: [String: (seed: String, rank: Int)] = [:]
        for (seed, list) in zip(seeds, lists) {
            for (rank, t) in list.enumerated() where best[t.id].map({ rank < $0.rank }) ?? true {
                best[t.id] = (seed, rank)
            }
        }
        return best.mapValues(\.seed)
    }

    /// Autoplay was switched off, or repeat on: take back what autoplay lined up.
    private func autoChanged() {
        if autoOn || similarRun { lineUpAuto() } else { dropPendingAuto(); refreshNext() }
    }

    /// Removes autoplayed tracks that haven't played yet.
    private func dropPendingAuto() {
        guard let i = index else { return }
        let before = queue.count
        queue = queue.enumerated().filter { $0.offset <= i || !$0.element.auto }.map(\.element)
        if queue.count != before { loaded = loaded.filter { $0 < queue.count } }
    }

    // MARK: Lock screen and Control Center

    /// A lock screen, Control Center, headphone or CarPlay control: the same as the in-app control, so it plays
    /// here, or goes to the other device as a hub command in remote mode.
    func lockScreen(_ command: LockScreenCommand) {
        switch command {
        case .play: setPaused(false)
        case .pause: setPaused(true)
        case .toggle: toggle()
        case .next: next()
        case .previous: previous()
        case .seek(let to): seek(to: to)
        }
    }

    private func setupRemoteCommands() {
        let c = MPRemoteCommandCenter.shared()
        func add(_ command: MPRemoteCommand, _ handler: @escaping (MPRemoteCommandEvent) -> MPRemoteCommandHandlerStatus) {
            commandTargets.append(CommandTarget(command: command, token: command.addTarget(handler: handler)))
        }
        add(c.playCommand) { [weak self] _ in self?.lockScreen(.play); return .success }
        add(c.pauseCommand) { [weak self] _ in self?.lockScreen(.pause); return .success }
        add(c.togglePlayPauseCommand) { [weak self] _ in self?.lockScreen(.toggle); return .success }
        add(c.nextTrackCommand) { [weak self] _ in self?.lockScreen(.next); return .success }
        add(c.previousTrackCommand) { [weak self] _ in self?.lockScreen(.previous); return .success }
        add(c.changePlaybackPositionCommand) { [weak self] e in
            guard let e = e as? MPChangePlaybackPositionCommandEvent else { return .commandFailed }
            self?.lockScreen(.seek(to: e.positionTime))
            return .success
        }
        c.skipForwardCommand.isEnabled = false
        c.skipBackwardCommand.isEnabled = false
    }

    /// What the lock screen shows now (the info without artwork). Tests read it.
    var nowPlaying: NowPlayingInfo? {
        NowPlayingInfo.make(item: current, duration: duration, position: position, paused: paused, buffering: buffering,
                            waiting: waiting, device: isRemote ? mirroredDevice : nil)
    }

    #if DEBUG
    /// Tests: the info the lock screen was last given (nil: cleared or never written), and how many writes.
    var publishedNowPlaying: NowPlayingInfo? { published?.info }
    @ObservationIgnored private(set) var nowPlayingWrites = 0
    /// Tests: the artwork object the lock screen was last given.
    var publishedArtwork: MPMediaItemArtwork? { published?.info == nil ? nil : artwork?.item }
    #endif

    /// Runs on every change to the track, pause, buffering, waiting or position (seek); writes only when what the lock
    /// screen shows changed.
    private func updateNowPlaying() {
        guard !holdNowPlaying else { return }
        let center = MPNowPlayingInfoCenter.default()
        guard let now = nowPlaying else {
            guard published != Written(info: nil, image: nil) else { return }
            published = Written(info: nil, image: nil)
            center.nowPlayingInfo = nil
            center.playbackState = .stopped
            return
        }
        // The lock screen, Dynamic Island, Control Center and CarPlay always get artwork: the cover, or the
        // flat no-cover tile when there's none (or none yet, with nothing before it to keep showing).
        let img = artworkImage ?? NoCoverArt.image
        let write = Written(info: now, image: ObjectIdentifier(img))
        guard write != published else { return }
        published = write
        if artwork?.image !== img { artwork = (img, Self.artworkItem(img)) }
        var info = now.dictionary
        info[MPMediaItemPropertyArtwork] = artwork?.item
        center.nowPlayingInfo = info
        center.playbackState = paused ? .paused : .playing
        #if DEBUG
        nowPlayingWrites += 1
        #endif
        Self.log.debug("now playing: elapsed \(now.elapsed, format: .fixed(precision: 2)) rate \(now.rate) \(now.playing ? "playing" : "paused")")
    }

    /// Nonisolated: MediaPlayer calls the request handler on its own queue, and a closure made on the main actor would
    /// stop the app there (Swift 6 checks a main-actor closure's thread when it runs).
    nonisolated private static func artworkItem(_ img: UIImage) -> MPMediaItemArtwork {
        MPMediaItemArtwork(boundsSize: img.size) { _ in img }
    }

    /// While a cover loads the previous one stays up (no placeholder flash); no cover, or one that won't load,
    /// gets the no-cover tile.
    private func loadArtwork(_ item: QueueItem) {
        guard let url = ImageStore.fullSize(item.artwork, api: app?.api, offline: app?.offline ?? false) else { artworkImage = NoCoverArt.image; return updateNowPlaying() }
        let id = item.id
        Task {
            let img = await ImageStore.shared.image(url)
            guard current?.id == id else { return }
            artworkImage = img ?? NoCoverArt.image
            updateNowPlaying()
        }
    }

    // MARK: Audio session: calls, Siri, unplugged headphones

    /// A call, Siri or another app took the session (`began`), or gave it back. While the silence holds or waits on an
    /// interruption, it is the silence's: that includes the minute after a hub drop, when this iPhone is no longer in
    /// remote mode but the silence still holds.
    func interruption(began: Bool, resume: Bool) {
        if isRemote || silence.holding || silence.interrupted {
            if began { if silence.holding { silence.interruptionBegan() } } else { silence.interruptionEnded(resume: resume) }
            return
        }
        if began { setPaused(true) } else if resume { setPaused(false) }
    }

    private func observeSession() {
        let nc = NotificationCenter.default
        observers.append(nc.addObserver(forName: AVAudioSession.interruptionNotification, object: nil, queue: .main) { [weak self] n in
            guard let raw = n.userInfo?[AVAudioSessionInterruptionTypeKey] as? UInt, let type = AVAudioSession.InterruptionType(rawValue: raw) else { return }
            let resume = (n.userInfo?[AVAudioSessionInterruptionOptionKey] as? UInt).map { AVAudioSession.InterruptionOptions(rawValue: $0).contains(.shouldResume) } ?? false
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { self?.interruption(began: type == .began, resume: resume) }
        })
        observers.append(nc.addObserver(forName: AVAudioSession.routeChangeNotification, object: nil, queue: .main) { [weak self] n in
            guard let raw = n.userInfo?[AVAudioSessionRouteChangeReasonKey] as? UInt,
                  AVAudioSession.RouteChangeReason(rawValue: raw) == .oldDeviceUnavailable else { return }
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { if self?.isRemote == false { self?.setPaused(true) } }
        })
    }

    /// A lock screen command's target, to remove when this player goes.
    private struct CommandTarget {
        let command: MPRemoteCommand
        let token: Any
    }

    /// Only previews and tests let a `Player` go; the app's lives as long as the app. The `MPV` goes with it.
    isolated deinit {
        for t in commandTargets { t.command.removeTarget(t.token) }
        observers.forEach(NotificationCenter.default.removeObserver)
    }
}
