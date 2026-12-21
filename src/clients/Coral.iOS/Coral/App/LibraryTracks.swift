import Foundation
import Observation

/// A run of tracks under one letter on the Tracks page: `range` indexes `TrackList.tracks`.
struct TrackGroup: Equatable, Sendable {
    let letter: String
    let range: Range<Int>
}

/// What the Tracks page draws: every track in page order (sorted, A to Z, then the names under #) and the letter
/// groups. Built off the main thread, once per sort and track list; `body` only reads it (`docs/ios-code-rules.md`).
struct TrackList: Sendable {
    /// Each list gets its own id, so a search result can tell which list it came from.
    let id: UUID
    let tracks: [Track]
    /// Each track's letter, folded once (`ArtistGroups.letter`), for regrouping a search without folding again.
    let letters: [String]
    let groups: [TrackGroup]

    init(tracks: [Track], letters: [String]) {
        id = UUID()
        self.tracks = tracks
        self.letters = letters
        groups = Self.runs(letters)
    }

    /// The server's order made A to Z by title (the Tracks page's base order).
    nonisolated static func byTitle(_ tracks: [Track]) -> [Track] {
        tracks.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
    }

    /// `all` (A to Z by title) in the page's order for `sort` ("title" or "artist"): sorted, then the names that go
    /// under # last. The same compares as before, in the same order, so ties keep their order. Each name is folded
    /// once, and the split and the groups are one pass each.
    nonisolated static func build(_ all: [Track], sort: String) -> TrackList {
        let byArtist = sort == "artist"
        let names: [String]
        let order: [Int]
        if byArtist {
            let lines = all.map(\.artistLine)
            order = all.indices.sorted { a, b in
                let c = lines[a].localizedStandardCompare(lines[b])
                return c == .orderedSame ? all[a].title.localizedStandardCompare(all[b].title) == .orderedAscending : c == .orderedAscending
            }
            names = lines
        } else {
            order = Array(all.indices)
            names = all.map(\.title)
        }
        let letter = names.map(ArtistGroups.letter)
        var tracks: [Track] = [], letters: [String] = [], hashed: [Int] = []
        tracks.reserveCapacity(all.count); letters.reserveCapacity(all.count)
        for i in order {
            if letter[i] == "#" { hashed.append(i) } else { tracks.append(all[i]); letters.append(letter[i]) }
        }
        for i in hashed { tracks.append(all[i]); letters.append("#") }
        return TrackList(tracks: tracks, letters: letters)
    }

    /// The tracks whose title, artist line or album name has `query` (trimmed), in the same order and regrouped.
    /// An empty query gives the list itself.
    nonisolated func filtered(_ query: String) -> TrackList {
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return self }
        var kept: [Track] = [], keptLetters: [String] = []
        for (i, t) in tracks.enumerated()
        where t.title.localizedStandardContains(q) || t.artistLine.localizedStandardContains(q) || t.album.name.localizedStandardContains(q) {
            kept.append(t); keptLetters.append(letters[i])
        }
        return TrackList(tracks: kept, letters: keptLetters)
    }

    /// A row: the track and its place in `tracks` (where playback starts).
    struct Row: Identifiable {
        let index: Int
        let track: Track
        var id: String { track.id }
    }

    /// The rows of one group, made as they are read.
    func rows(_ g: TrackGroup) -> LazyMapCollection<Range<Int>, Row> {
        g.range.lazy.map { [tracks] in Row(index: $0, track: tracks[$0]) }
    }

    /// Runs of the same letter, in one pass.
    nonisolated static func runs(_ letters: [String]) -> [TrackGroup] {
        var out: [TrackGroup] = []
        var start = 0
        for i in letters.indices where i + 1 == letters.count || letters[i + 1] != letters[i] {
            out.append(TrackGroup(letter: letters[i], range: start..<(i + 1)))
            start = i + 1
        }
        return out
    }
}

/// /api/tracks, for the Tracks page and its count on the Playlists tab.
@MainActor @Observable
final class LibraryTracks {
    /// Every track, A to Z by title.
    private(set) var tracks: [Track]?
    private(set) var tracksError: String?
    /// The page's lists by sort. Built off the main thread by `prepare(sort:)`. A list from older tracks stays until
    /// the list for the new tracks is ready, so the page never goes blank between them.
    private(set) var lists: [String: TrackList] = [:]
    @ObservationIgnored weak var app: AppModel?
    /// Owned here, not by the page that asked: leaving the Playlists tab mustn't cancel it under the Tracks page.
    @ObservationIgnored private var loading: Task<Void, Never>?
    /// Each load's number. A load writes only while it is the latest: a forced reload or a sign-out starts a new
    /// number, so an older load that finishes later changes nothing.
    @ObservationIgnored private var loadNumber = 0
    /// Bumped each time `tracks` is set, so lists built from older tracks are dropped.
    @ObservationIgnored private var generation = 0
    /// The source each list was built from (it changes with `lists`).
    @ObservationIgnored private var listSources: [String: Source] = [:]
    #if DEBUG
    /// How many lists were built (tests).
    @ObservationIgnored private(set) var builds = 0
    #endif

    /// Where the page's tracks come from: the server's list, or the downloaded tracks until (or unless) it answers.
    enum Source: Hashable {
        case server(Int)
        case local(Int)
    }

    /// The page's source now. Reading it in `body` follows the tracks and, before the server answers, the downloads.
    var source: Source? {
        if tracks != nil { return .server(generation) }
        guard let downloads = app?.downloads, !downloads.localTracks.isEmpty else { return nil }
        return .local(downloads.localGeneration)
    }

    /// Whether the list for `sort` on screen is the downloaded tracks (their rows carry the ↓ mark).
    func showsLocal(_ sort: String) -> Bool {
        if case .local = listSources[sort] { return true }
        return false
    }

    /// Builds the list for `sort` off the main thread, unless it is built already for the current source.
    func prepare(sort: String) async {
        guard let key = source else { return }
        guard lists[sort] == nil || listSources[sort] != key else { return }
        // The server's tracks are sorted by title already; the downloaded ones are sorted here.
        let server = tracks
        let all = server ?? app?.downloads.localTracks ?? []
        let list = await Task.detached(priority: .userInitiated) {
            TrackList.build(server == nil ? TrackList.byTitle(all) : all, sort: sort)
        }.value
        // Still the current tracks (a newer load or download builds again).
        guard source == key else { return }
        #if DEBUG
        builds += 1
        #endif
        // Lists from older tracks go now that the new one is here; until now they stayed on screen.
        for (s, from) in listSources where from != key { lists[s] = nil; listSources[s] = nil }
        listSources[sort] = key
        lists[sort] = list
    }

    /// The whole library can be a large answer: it keeps the session's limits (10 s idle, 30 s in all) rather than
    /// the 4 s first-load limit, since the downloaded tracks show meanwhile. Mapping and sorting run off the main thread.
    func loadTracks(force: Bool = false) async {
        guard let api = app?.api else { return }
        await load(force: force) { try await api.run { try await $0.tracks().ok.body.json } }
    }

    /// `loadTracks` with the request passed in (tests give their own).
    func load(force: Bool, fetch: @escaping @Sendable () async throws -> [Components.Schemas.TrackDto]) async {
        guard force || tracks == nil else { return }
        if loading == nil || force {
            loadNumber += 1
            let number = loadNumber
            loading?.cancel()
            loading = Task {
                defer { if number == loadNumber { loading = nil } }
                do {
                    var all = try await fetch()
                    #if DEBUG
                    // Performance runs: CORAL_DEBUG_TRACK_COPIES repeats the answer (new ids), for a library of saturn's size.
                    if let n = Int(ProcessInfo.processInfo.environment["CORAL_DEBUG_TRACK_COPIES"] ?? ""), n > 1 {
                        all = (0..<n).flatMap { c in all.map { t in var t = t; if c > 0 { t.id += "-\(c)" }; return t } }
                    }
                    #endif
                    let answer = all
                    let sorted = await Task.detached(priority: .userInitiated) { TrackList.byTitle(answer.map(Track.init)) }.value
                    guard number == loadNumber else { return }
                    set(sorted)
                    tracksError = nil
                } catch {
                    guard number == loadNumber else { return }
                    tracksError = error.localizedDescription
                }
            }
        }
        await loading?.value
    }

    private func set(_ all: [Track]) {
        generation += 1
        tracks = all
    }

    func reset() { loadNumber += 1; loading?.cancel(); loading = nil; tracks = nil; tracksError = nil; lists = [:]; listSources = [:] }

    #if DEBUG
    /// Previews and shot cases: a fixed track list (A to Z by title), no server.
    func design(tracks: [Track]) { set(TrackList.byTitle(tracks)) }
    #endif
}
