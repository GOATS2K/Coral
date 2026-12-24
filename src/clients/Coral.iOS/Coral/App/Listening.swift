import Foundation
import Observation

/// What was played on this phone (kept on the phone only, as in the prototype), and what Home shows from it: the
/// album last played and the artists played most. Those change only when their value changes, so a track start
/// redraws Home only when New to you or Favourites change.
@MainActor @Observable
final class Listening {
    /// Every count. Views that need all of it read it (Recently played's row offline, an artist's most played).
    private(set) var history: History
    /// The album of the last track that started (New to you).
    private(set) var lastAlbum: String?
    /// Bumped by `clear`: a saved history still loading then belongs to nobody any more.
    @ObservationIgnored private(set) var clears = 0
    /// Bumped when the server's history came in: Home picks its lists again.
    private(set) var merges = 0
    /// Library artists that were played, most played first; ties keep the artist list's A to Z order.
    private(set) var rankedArtists: [String] = []
    /// Each library artist's place in the A to Z list.
    @ObservationIgnored private var position: [String: Int] = [:]

    /// Where a play is saved: the app database. Tests give their own store, or none for a history that isn't saved.
    @ObservationIgnored private let store: LibraryStore?
    #if DEBUG
    /// A preview or shot case set its own history: the saved one doesn't replace it.
    @ObservationIgnored private var designed = false
    #endif

    /// Starts empty: `apply` sets the saved history once the store has loaded it, off the main thread.
    init(store: LibraryStore?) {
        self.store = store
        history = History()
    }

    /// The saved history, at launch. Plays since launch are added on top.
    func apply(_ saved: History) {
        #if DEBUG
        if designed { return }
        #endif
        var h = saved
        for (k, v) in history.albums { h.albums[k, default: 0] += v }
        for (k, v) in history.artists { h.artists[k, default: 0] += v }
        for (k, v) in history.songs { h.songs[k, default: 0] += v }
        h.songInfo.merge(history.songInfo) { _, new in new }
        h.albumPlayed.merge(history.albumPlayed) { _, new in new }
        if let last = history.lastAlbum { h.lastAlbum = last }
        history = h
        if lastAlbum != h.lastAlbum { lastAlbum = h.lastAlbum }
        let ranked = Self.rank(history.artists, position: position)
        if ranked != rankedArtists { rankedArtists = ranked }
    }

    /// Another account, or none: everything goes, here and in the store.
    func clear() {
        clears += 1
        store?.send(.clearHistory)
        history = History()
        lastAlbum = nil
        rankedArtists = []
    }

    /// The server's history (`ListeningRestore`). A play made here since sign-in can be in it too, so the higher number
    /// counts, and nothing is added up.
    func merge(_ server: History) {
        store?.send(.mergeHistory(server))
        var h = history
        h.albums.merge(server.albums, uniquingKeysWith: max)
        h.artists.merge(server.artists, uniquingKeysWith: max)
        h.songs.merge(server.songs, uniquingKeysWith: max)
        h.songInfo.merge(server.songInfo) { mine, _ in mine }
        h.albumPlayed.merge(server.albumPlayed, uniquingKeysWith: max)
        h.lastAlbum = h.lastAlbum ?? server.lastAlbum
        history = h
        if lastAlbum != h.lastAlbum { lastAlbum = h.lastAlbum }
        let ranked = Self.rank(h.artists, position: position)
        if ranked != rankedArtists { rankedArtists = ranked }
        merges += 1
    }

    /// The library's artists changed: rank the played ones again.
    func update(artists: [LibraryArtist]) {
        position = Dictionary(artists.enumerated().map { ($0.element.id, $0.offset) }, uniquingKeysWith: { a, _ in a })
        let ranked = Self.rank(history.artists, position: position)
        if ranked != rankedArtists { rankedArtists = ranked }
    }

    /// A track started. Its artists each gain one play, so each can only move up: it moves past the artists it now
    /// beats, with no sort.
    func remember(_ track: Track, at time: Double = Date().timeIntervalSince1970) {
        history.albums[track.album.id, default: 0] += 1
        var ranked = rankedArtists
        for a in track.artists {
            history.artists[a.id, default: 0] += 1
            if position[a.id] != nil { Self.raise(a.id, in: &ranked, plays: history.artists, position: position) }
        }
        history.songs[track.id, default: 0] += 1
        history.songInfo[track.id] = track
        history.lastAlbum = track.album.id
        history.albumPlayed[track.album.id] = time
        store?.send(.played(track, at: time))
        if lastAlbum != track.album.id { lastAlbum = track.album.id }
        if ranked != rankedArtists { rankedArtists = ranked }
    }

    /// The artist's songs you've played most on this phone, most played first.
    func mostPlayed(artist: String) -> [Track] {
        history.songInfo.values
            .filter { t in t.artists.contains { $0.id == artist } }
            .sorted { (history.songs[$0.id] ?? 0, $1.title) > (history.songs[$1.id] ?? 0, $0.title) }
    }

    #if DEBUG
    /// Previews and shot cases: a fixed history, not saved.
    func design(_ h: History) {
        designed = true
        history = h
        lastAlbum = h.lastAlbum
        rankedArtists = Self.rank(h.artists, position: position)
    }
    #endif

    /// The played artists in `position`, most played first, ties in `position` order.
    nonisolated static func rank(_ plays: [String: Int], position: [String: Int]) -> [String] {
        plays.keys.filter { position[$0] != nil }.sorted { beats($0, $1, plays: plays, position: position) }
    }

    /// Moves `id` up past the artists it now beats (adding it at the end first if it is new). One pass.
    nonisolated static func raise(_ id: String, in ranked: inout [String], plays: [String: Int], position: [String: Int]) {
        var i = ranked.firstIndex(of: id) ?? { ranked.append(id); return ranked.count - 1 }()
        while i > 0, beats(id, ranked[i - 1], plays: plays, position: position) {
            ranked.swapAt(i, i - 1)
            i -= 1
        }
    }

    nonisolated private static func beats(_ a: String, _ b: String, plays: [String: Int], position: [String: Int]) -> Bool {
        let x = plays[a] ?? 0, y = plays[b] ?? 0
        return x == y ? position[a]! < position[b]! : x > y
    }
}

/// Encoded only by tests and the fake stores (DEBUG); the app keeps it in rows (`LibraryStore`).
struct History: Codable, Sendable {
    var albums: [String: Int] = [:]
    var artists: [String: Int] = [:]
    var lastAlbum: String?
    /// Plays per song, and the song itself so the artist page can show it without asking the server.
    var songs: [String: Int] = [:]
    var songInfo: [String: Track] = [:]
    /// When each album was last played (seconds since 1970), for the Albums tab's Recently played sort.
    var albumPlayed: [String: Double] = [:]

    init() {}

    /// History saved before songs were counted has no songs keys. History saved before the generated API client
    /// was keyed by UUID; its counts carry over under the server's lowercase ids, but its songs' details no longer
    /// decode and are dropped.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        func counts(_ key: CodingKeys) -> [String: Int] {
            if let counts = try? c.decodeIfPresent([String: Int].self, forKey: key) { return counts }
            let old = (try? c.decodeIfPresent([UUID: Int].self, forKey: key)) ?? [:]
            return Dictionary(uniqueKeysWithValues: old.map { ($0.key.uuidString.lowercased(), $0.value) })
        }
        albums = counts(.albums)
        artists = counts(.artists)
        lastAlbum = (try? c.decodeIfPresent(String.self, forKey: .lastAlbum))?.lowercased()
        songs = counts(.songs)
        songInfo = (try? c.decodeIfPresent([String: Track].self, forKey: .songInfo)) ?? [:]
        albumPlayed = (try? c.decodeIfPresent([String: Double].self, forKey: .albumPlayed)) ?? [:]
    }

    /// The `UserDefaults` key older builds kept the history under. `LibraryImport` reads it once (upgraded first:
    /// `init(from:)` drops songs that don't decode instead of failing, task 152), then removes it.
    static let key = "history"
}
