import Foundation

/// R82: what the app shows while the server can't be reached, built from what's on this phone.
///
/// The album list and the details of albums with downloaded tracks are saved whenever they load, so a launch with no
/// server still has names, years and covers. Everything here is filtered to tracks whose file is on disk.
@MainActor
@Observable
final class OfflineLibrary {
    @ObservationIgnored weak var app: AppModel?

    /// Album details by id, saved when an album page loads or a download needs it.
    private(set) var details: [String: AlbumDetail] = [:]

    private static let dir: URL = {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appending(path: "Offline", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private static var albumsFile: URL { dir.appending(path: "albums.json") }
    private static var detailsFile: URL { dir.appending(path: "details.json") }
    private static var artistsFile: URL { dir.appending(path: "artists.json") }

    init() {
        if let d = try? Data(contentsOf: Self.detailsFile), let saved = try? JSONDecoder().decode([String: AlbumDetail].self, from: d) {
            details = saved
        }
    }

    // MARK: Saving

    /// The album list as last loaded, for a launch with no server.
    static func savedAlbums() -> [Album] {
        guard let d = try? Data(contentsOf: albumsFile) else { return [] }
        return (try? JSONDecoder().decode([Album].self, from: d)) ?? []
    }

    static func save(albums: [Album]) {
        let file = albumsFile
        Task.detached(priority: .utility) {
            if let d = try? JSONEncoder().encode(albums) { try? d.write(to: file, options: .atomic) }
        }
    }

    /// The artist list as last loaded (final44 revised), so offline still lists every artist.
    static func savedArtists() -> [ArtistListItem]? {
        guard let d = try? Data(contentsOf: artistsFile) else { return nil }
        return try? JSONDecoder().decode([ArtistListItem].self, from: d)
    }

    static func save(artists: [ArtistListItem]) {
        let file = artistsFile
        Task.detached(priority: .utility) {
            if let d = try? JSONEncoder().encode(artists) { try? d.write(to: file, options: .atomic) }
        }
    }

    /// Keeps an album's details (every album page that loads), so offline it lists all its tracks (R82AlbumOffline).
    func save(_ d: AlbumDetail) {
        guard details[d.id] != d else { return }
        details[d.id] = d
        persist()
    }

    private func persist() {
        let snapshot = details, file = Self.detailsFile
        Task.detached(priority: .utility) {
            if let d = try? JSONEncoder().encode(snapshot) { try? d.write(to: file, options: .atomic) }
        }
    }

    /// Online: fetches the details of downloaded albums not saved yet, and keeps their covers (finding 52) and the
    /// downloads' own (playlists) on the phone.
    func sync() async {
        guard let app, let api = app.api else { return }
        var art = albumIds.compactMap { app.albumsById[$0]?.artworks } + app.downloads.items.compactMap(\.artwork)
        art += app.downloads.items.flatMap(\.entries).compactMap { app.albumsById[$0.track.album.id]?.artworks }
        var seen = Set<String>()
        for a in art where seen.insert(a.medium).inserted {
            for path in [a.small, a.medium, a.original] { if let u = api.url(path) { await ImageStore.shared.pin(u) } }
        }
        // Every album a download has a track from (its files may still be on the way).
        let wanted = Set(app.downloads.items.flatMap(\.entries).map(\.track.album.id))
        for id in wanted where details[id] == nil {
            guard !app.offline else { return }
            if let d = try? await api.run({ try await $0.album(path: .init(albumId: id)).ok.body.json }) { save(d) }
        }
    }

    func reset() {
        details = [:]
        try? FileManager.default.removeItem(at: Self.albumsFile)
        try? FileManager.default.removeItem(at: Self.detailsFile)
    }

    // MARK: What's downloaded

    /// Every downloaded track, once each.
    var tracks: [Track] { app?.downloads.localTracks ?? [] }

    var albumIds: Set<String> { Set(tracks.map(\.album.id)) }

    /// An album's details offline: as saved, or built from the library's album and its downloaded tracks.
    func detail(_ id: String) -> AlbumDetail? {
        Self.detail(saved: details[id], album: app?.albumsById[id], local: details[id] == nil ? tracks(album: id) : [])
    }

    /// The saved details, or details built from the library's album and its downloaded tracks; nil with neither.
    nonisolated static func detail(saved: AlbumDetail?, album a: Album?, local: [Track]) -> AlbumDetail? {
        if let saved { return saved }
        guard !local.isEmpty, let a else { return nil }
        return AlbumDetail(id: a.id, name: a.name, artists: a.artists, _type: a._type, releaseYear: a.releaseYear,
                           artworks: a.artworks, createdAt: a.createdAt, favorited: a.favorited, tracks: local, genres: nil)
    }

    /// An album's downloaded tracks, in album order.
    func tracks(album id: String) -> [Track] { Track.albumOrder(tracks.filter { $0.album.id == id }) }

    /// Downloaded albums with a track crediting the artist, the same test offline search uses (finding 59): a
    /// featured artist, or one on a compilation, has music on the phone even with no album of their own.
    func albums(crediting artist: String) -> [Album] {
        let ids = Set(tracks.filter { $0.artists.contains { $0.id == artist } }.map(\.album.id))
        return ids.compactMap { app?.albumsById[$0] }
    }

    // MARK: Search (R82SearchOffline)

    /// Searches the saved library by name (R82SearchOffline: everything, greyed where nothing is on the phone), as the
    /// server's search would rank them: names that start with the term first.
    func search(_ term: String) -> SearchResult {
        guard let app else { return .init(artists: [], albums: [], tracks: [], totalArtists: 0, totalAlbums: 0, totalTracks: 0) }
        let q = term.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
        func rank(_ s: String) -> Int? {
            let f = s.folding(options: [.caseInsensitive, .diacriticInsensitive], locale: nil)
            return f.hasPrefix(q) ? 0 : f.contains(q) ? 1 : nil
        }
        // Finding 54: as online, an album or track also matches on its artists (ranked after its own name).
        func ranked<T>(_ xs: [T], _ name: (T) -> String, artists: (T) -> String = { _ in "" }) -> [T] {
            xs.compactMap { x in (rank(name(x)) ?? rank(artists(x)).map { $0 + 2 }).map { (x, $0) } }
                .sorted { $0.1 < $1.1 }.map(\.0)
        }
        let artists = ranked(app.artists, \.name).map { ArtistRef(id: $0.id, name: $0.name, favorited: false) }
        let albums = ranked(app.albums, \.name, artists: \.artistLine)
        var seen = Set<String>()
        let known = (self.tracks + details.values.flatMap(\.tracks)).filter { seen.insert($0.id).inserted }
        let tracks: [Components.Schemas.TrackDto] = ranked(known, \.title, artists: { $0.artists.map(\.name).joined(separator: " ") }).compactMap { t in
            guard let a = app.albumsById[t.album.id] else { return nil }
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
