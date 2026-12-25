import Foundation

/// What the app shows while the server can't be reached, built from what's on this phone.
///
/// The album list and the details of albums with downloaded tracks are saved whenever they load, so a launch with no
/// server still has names, years and covers. Everything here is filtered to tracks whose file is on disk.
@MainActor
@Observable
final class OfflineLibrary {
    @ObservationIgnored weak var app: AppModel?

    /// Album details by id, saved when an album page loads or a download needs it.
    private(set) var details: [String: AlbumDetail] = [:]
    /// Covers kept on the phone (their medium path), so `sync` fetches only the new ones.
    @ObservationIgnored private var pinned: Set<String> = []
    /// Albums whose page loaded since launch: a prune that runs later doesn't drop them from memory.
    @ObservationIgnored private var openedNow: Set<String> = []
    @ObservationIgnored private let store: LibraryStore?
    /// Album details not opened for this long are pruned, unless a download has a track from the album.
    nonisolated static let keepUnopened: TimeInterval = 90 * 86_400
    /// Starts empty: `apply` sets what's saved once the store has loaded it, off the main thread.
    init(store: LibraryStore?) { self.store = store }

    /// What's saved, at launch. Details saved since launch stay.
    func apply(details saved: [String: AlbumDetail], pinned: Set<String>) {
        self.pinned.formUnion(pinned)
        details = saved.merging(details) { _, new in new }
    }

    // MARK: Saving

    /// Keeps an album's details (every album page that loads), so offline it lists all its tracks.
    func save(_ d: AlbumDetail) {
        let now = Date().timeIntervalSince1970
        let first = openedNow.insert(d.id).inserted
        if details[d.id] != d {
            details[d.id] = d
            store?.send(.detail(d, opened: now))
        } else if first {
            // Once per launch: when the page was last opened, for pruning.
            store?.send(.opened(d.id, at: now))
        }
    }

    /// Once per launch, after the downloads have loaded: drops details in no download, not opened for 90 days.
    func prune(now: Double = Date().timeIntervalSince1970) async {
        guard let store, let app else { return }
        let keep = Set(app.downloads.items.flatMap(\.entries).map(\.track.album.id))
        let gone = await store.prune(keep: keep, before: now - Self.keepUnopened)
        for id in gone where !openedNow.contains(id) { details[id] = nil }
    }

    /// Online: fetches the details of downloaded albums not saved yet, and keeps their covers and the
    /// downloads' own (playlists) on the phone. Covers kept by an earlier sync are skipped.
    func sync() async {
        guard let app, let api = app.api else { return }
        var art = albumIds.compactMap { app.catalog.albumsById[$0]?.artworks } + app.downloads.items.compactMap(\.artwork)
        art += app.downloads.items.flatMap(\.entries).compactMap { app.catalog.albumsById[$0.track.album.id]?.artworks }
        await pin(art, url: { api.url($0) }) { await ImageStore.shared.pin($0) }
        // Every album a download has a track from (its files may still be on the way).
        let wanted = Set(app.downloads.items.flatMap(\.entries).map(\.track.album.id))
        for id in wanted where details[id] == nil {
            guard !app.reachability.offline else { return }
            if let d = try? await api.run({ try await $0.album(path: .init(albumId: id)).ok.body.json }) { save(d) }
        }
    }

    /// Keeps the covers not kept yet on the phone, every size. One counts as kept once all its sizes are; a failed
    /// one is tried again on the next sync.
    func pin(_ art: [Artwork], url: (String) -> URL?, pin: (URL) async -> Bool) async {
        var seen = Set<String>()
        for a in art where !pinned.contains(a.medium) && seen.insert(a.medium).inserted {
            var all = true
            for path in [a.small, a.medium, a.original] {
                if let u = url(path) { if await !pin(u) { all = false } } else { all = false }
            }
            if all {
                pinned.insert(a.medium)
                store?.send(.pinned([a.medium]))
            }
        }
    }

    /// Sign out: the album and artist lists and the details go.
    func reset() {
        details = [:]
        store?.send(.clearLibrary)
    }

    // MARK: What's downloaded

    /// Every downloaded track, once each.
    var tracks: [Track] { app?.downloads.localTracks ?? [] }

    var albumIds: Set<String> { Set(tracks.map(\.album.id)) }

    /// An album's details offline: as saved, or built from the library's album and its downloaded tracks.
    func detail(_ id: String) -> AlbumDetail? {
        Self.detail(saved: details[id], album: app?.catalog.albumsById[id], local: details[id] == nil ? tracks(album: id) : [])
    }

    /// The saved details (with the library's date when they were saved without one), or details built from the library's
    /// album and its downloaded tracks; nil with neither.
    nonisolated static func detail(saved: AlbumDetail?, album a: Album?, local: [Track]) -> AlbumDetail? {
        if var saved {
            if saved.releaseDate == nil { saved.releaseDate = a?.releaseDate }
            return saved
        }
        guard !local.isEmpty, let a else { return nil }
        return AlbumDetail(id: a.id, name: a.name, artists: a.artists, _type: a._type, releaseYear: a.releaseYear,
                           releaseDate: a.releaseDate, artworks: a.artworks, createdAt: a.createdAt, favorited: a.favorited, genres: [], tracks: local)
    }

    /// An album's downloaded tracks, in album order.
    func tracks(album id: String) -> [Track] { Track.albumOrder(tracks.filter { $0.album.id == id }) }

    /// Downloaded albums with a track crediting the artist, the same test offline search uses: a
    /// featured artist, or one on a compilation, has music on the phone even with no album of their own.
    func albums(crediting artist: String) -> [Album] {
        let ids = Set(tracks.filter { $0.artists.contains { $0.id == artist } }.map(\.album.id))
        return ids.compactMap { app?.catalog.albumsById[$0] }
    }

    // MARK: Search

    /// Searches the saved library by name (everything, greyed where nothing is on the phone), as the
    /// server's search would rank them: names that start with the term first.
    func search(_ term: String) -> SearchResult {
        guard let app else { return .init(artists: [], albums: [], tracks: [], totalArtists: 0, totalAlbums: 0, totalTracks: 0) }
        let q = term.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
        func rank(_ s: String) -> Int? {
            let f = s.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
            return f.hasPrefix(q) ? 0 : f.contains(q) ? 1 : nil
        }
        // As online, an album or track also matches on its artists (ranked after its own name).
        func ranked<T>(_ xs: [T], _ name: (T) -> String, artists: (T) -> String = { _ in "" }) -> [T] {
            xs.compactMap { x in (rank(name(x)) ?? rank(artists(x)).map { $0 + 2 }).map { (x, $0) } }
                .sorted { $0.1 < $1.1 }.map(\.0)
        }
        let artists = ranked(app.catalog.artists, \.name).map { ArtistRef(id: $0.id, name: $0.name, favorited: false) }
        let albums = ranked(app.catalog.albums, \.name, artists: \.artistLine)
        var seen = Set<String>()
        let known = (self.tracks + details.values.flatMap(\.tracks)).filter { seen.insert($0.id).inserted }
        let tracks: [Components.Schemas.TrackDto] = ranked(known, \.title, artists: { $0.artists.map(\.name).joined(separator: " ") }).compactMap { t in
            guard let a = app.catalog.albumsById[t.album.id] else { return nil }
            return .init(id: t.id, title: t.title, durationInSeconds: t.durationInSeconds, trackNumber: t.trackNumber,
                         discNumber: t.discNumber, sortIndex: t.sortIndex, artists: t.artists, album: a, genre: t.genre,
                         genres: t.genres, favorited: t.favorited, format: t.format)
        }
        typealias Top = Components.Schemas.SearchTopResult
        var top: Top?
        if let a = artists.first, rank(a.name) == 0 { top = Top(kind: .artist, artist: a) }
        else if let a = albums.first, rank(a.name) == 0 { top = Top(kind: .album, album: a) }
        else if let t = tracks.first { top = Top(kind: .track, track: t) }
        return .init(topResult: top, artists: artists, albums: albums, tracks: tracks,
                     totalArtists: Int32(artists.count), totalAlbums: Int32(albums.count), totalTracks: Int32(tracks.count))
    }
}
