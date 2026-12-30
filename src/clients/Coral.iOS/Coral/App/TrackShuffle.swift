import Foundation

/// Starts music from the Tracks page: Shuffle, Play and a tap on a row. Each is one request, and the queue holds at
/// most 600 tracks, so it starts at once with a library of any size. The downloaded tracks play without a request.
@MainActor
final class TrackShuffle {
    enum Start {
        case shuffle
        /// From the first row, in the list's order.
        case play
        /// The row at this place in the list it was drawn from.
        case row(Track, at: Int)
    }

    /// The most tracks one start plays from its row on.
    nonisolated static let most = 500
    /// The tracks before a tapped row, for Previous.
    static let before = 100
    /// Shuffle leaves out longer tracks (mixes, audiobooks).
    nonisolated static let longest = 1200

    weak var app: AppModel?
    /// Each start's number: an answer plays only while it is the latest.
    private var number = 0
    /// The start that is running (tests wait for it).
    private(set) var running: Task<Void, Never>?

    /// Starts from `list`, the list on screen when the user tapped.
    func start(_ start: Start, from list: TrackList, player: Player) {
        guard let app else { return }
        number += 1
        let n = number
        // A row that isn't on the phone says so, and the queue stays.
        if case .row(let t, _) = start, app.explainGreyed(t) { return }
        if list.source == .downloaded { return play(start, downloaded: list, player: player) }
        let api = app.api, starts = player.starts
        // Signed out, or the user started something else: the answer changes nothing.
        let current = { [weak self, weak app, weak player] in self?.number == n && app?.api === api && player?.starts == starts }
        running = Task {
            if !app.reachability.offline, let api {
                do {
                    let tracks = try await fetch(start, list.query, api)
                    guard current() else { return }
                    return play(start, answer: tracks, list: list, player: player)
                } catch {
                    guard current() else { return }
                    Log.player.error("start from Tracks failed: \(error.localizedDescription, privacy: .public)")
                    guard app.reachability.offline, !list.query.needsServer else { return sayFailed(start, app) }
                    if case .row(let t, _) = start, app.explainGreyed(t) { return }
                }
            }
            // Offline with the server's list on screen: the downloaded tracks, in the same sort and Find. A filtered list has
            // none: the phone can't filter.
            if list.query.needsServer { return sayFailed(start, app) }
            let local = await app.library.downloaded(list.query)
            guard current() else { return }
            play(start, downloaded: local, player: player)
        }
    }

    private func sayFailed(_ start: Start, _ app: AppModel) {
        app.nav.queueNotice = QueueNotice(text: Self.failure(start), cover: false)
    }

    static func failure(_ start: Start) -> String {
        if case .shuffle = start { "Can’t shuffle. Try again." } else { "Can’t play. Try again." }
    }

    /// The rows a start at `i` plays: up to 100 before it and 500 from it.
    static func window(at i: Int) -> Range<Int> { max(0, i - before)..<(i + most) }

    /// The rows a start at `i` plays from a list of `count`.
    static func window(at i: Int, in count: Int) -> Range<Int> { window(at: i).clamped(to: 0..<count) }

    /// The server's tracks for a start.
    private func fetch(_ start: Start, _ query: TrackQuery, _ api: CoralAPI) async throws -> [Track] {
        switch start {
        case .shuffle:
            let find = query.find.isEmpty ? nil : query.find
            return try await api.run {
                try await $0.shuffle(query: .init(find: find, limit: Int32(Self.most), keys: query.keys, bpmFrom: query.from, bpmTo: query.to,
                                                  seed: query.seed)).ok.body.json
            }
        case .play:
            return try await api.run { try await $0.page(query, offset: 0, limit: Self.most) }.tracks
        case .row(_, let i):
            let rows = Self.window(at: i)
            return try await api.run { try await $0.page(query, offset: rows.lowerBound, limit: rows.count) }.tracks
        }
    }

    private func play(_ start: Start, answer tracks: [Track], list: TrackList, player: Player) {
        guard case .row(let track, let i) = start else { return play(start, tracks, at: 0, player) }
        if let at = tracks.firstIndex(where: { $0.id == track.id }) { return play(start, tracks, at: at, player) }
        // The library changed and the track moved out of these rows: the rows on screen play.
        let rows = Self.window(at: i, in: list.tracks.count)
        play(start, Array(list.tracks[rows]), at: i - rows.lowerBound, player)
    }

    /// Plays from the downloaded tracks, with the server's rules for Shuffle.
    private func play(_ start: Start, downloaded list: TrackList, player: Player) {
        // Offline with nothing downloaded: the player says so.
        if list.tracks.isEmpty, app?.reachability.offline == true { return player.play(tracks: [], from: "Tracks") }
        switch start {
        case .shuffle:
            let hidden = app?.recommendations.hidden ?? []
            let all = list.query.find.isEmpty
                ? list.tracks.filter { $0.durationInSeconds <= Self.longest && !hidden.contains($0.id) } : list.tracks
            play(start, Array(all.shuffled().prefix(Self.most)), at: 0, player)
        case .play:
            play(start, Array(list.tracks.prefix(Self.most)), at: 0, player)
        case .row(let track, _):
            // The server can find a track by a name the phone doesn't match: then it plays alone.
            guard let i = list.tracks.firstIndex(where: { $0.id == track.id }) else { return play(start, [track], at: 0, player) }
            let rows = Self.window(at: i, in: list.tracks.count)
            play(start, Array(list.tracks[rows]), at: i - rows.lowerBound, player)
        }
    }

    /// Shuffle's tracks are in random order already and Play goes in the list's order, so both turn the shuffle button
    /// off. A row keeps it: with it on, the row plays first and the rest follow in random order.
    private func play(_ start: Start, _ tracks: [Track], at i: Int, _ player: Player) {
        // Nothing to play (every track is long or hidden): nothing changes, as in the web app (#466).
        guard !tracks.isEmpty else { return }
        if case .row = start {} else { player.shuffle = false }
        player.play(tracks: tracks, at: i, from: "Tracks", context: .tracks)
    }
}
