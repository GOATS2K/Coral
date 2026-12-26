import Foundation
import Observation

/// The library's albums and artists as the app lists them, loaded from the server and the saved library. Part of
/// `AppModel`.
@MainActor @Observable
final class Catalog {
    private(set) var albums: [Album] = [] { didSet { albumOrder.update(albums: albums, played: listening.history.albumPlayed) } }
    private(set) var albumsById: [String: Album] = [:]
    private(set) var artists: [LibraryArtist] = [] { didSet { artistIndex.update(artists: artists); listening.update(artists: artists) } }
    /// `artists` grouped by letter for the Artists tab, built once per change to the list.
    let artistIndex = ArtistIndex()
    /// `albums` in each Albums tab sort, built once per change.
    let albumOrder = AlbumOrder()
    /// What was played on this phone, and Home's lists from it.
    @ObservationIgnored private let listening: Listening
    /// Where the lists are saved (nil: nothing is saved).
    @ObservationIgnored private let store: LibraryStore?
    /// The launch's load of the saved library (loadLibrary waits for it, so it compares with what's saved).
    @ObservationIgnored var restoring: Task<Void, Never>?
    /// The server's artist list as last loaded (nil until a server that has it answers).
    @ObservationIgnored private var artistList: [ArtistListItem]?
    /// The server's album list as last loaded, in its order (what the store keeps).
    @ObservationIgnored private var serverAlbums: [Album] = []
    /// `albums` and `artists` show `serverAlbums` and `artistList` (false until the first lists are set).
    @ObservationIgnored private var listsShown = false
    /// Bumped on sign out: a library load that ends after it writes nothing.
    @ObservationIgnored private(set) var libraryGeneration = 0
    private(set) var libraryError: String?
    /// The server's list has arrived this launch, so an empty list means an empty library.
    private(set) var answered = false
    @ObservationIgnored private(set) var loading = false
    #if DEBUG
    /// A preview or shot case set its own albums or artists: the saved ones don't replace them.
    @ObservationIgnored private var designed = false
    #endif

    init(listening: Listening, store: LibraryStore?) {
        self.listening = listening
        self.store = store
    }

    /// The launch's saved lists (AppModel's restore): kept as the first load's base, and shown when signed in.
    func restore(albums: [Album], artists: [ArtistListItem]?, signedIn: Bool, generation: Int) async {
        guard generation == libraryGeneration, serverAlbums.isEmpty, !designedLists else { return }
        // What the rows hold, so the first load compares with them (signed out too: a later sign-in then
        // writes only what differs).
        serverAlbums = albums
        artistList = artists
        if signedIn {
            let lists = await Task.detached(priority: .userInitiated) { LibraryLists.build(albums, artistList: artists) }.value
            if generation == libraryGeneration { show(lists) }
        }
    }

    private var designedLists: Bool {
        #if DEBUG
        designed
        #else
        false
        #endif
    }

    /// Sign out: the lists go, and a load or restore still running writes nothing. The next session's load doesn't
    /// wait for it.
    func forget() {
        albums = []; albumsById = [:]; artists = []
        serverAlbums = []; artistList = nil; listsShown = false; libraryGeneration += 1
        loading = false
    }

    /// The server's lists, as `loadLibrary` fetches them.
    struct LibraryAnswer: Sendable {
        var albums: [Album]
        /// nil: the server has no artist list (or the call failed).
        var artists: [ArtistListItem]?
    }

    /// `loadLibrary` with the request passed in (tests give their own). The answer is compared with what's shown off
    /// the main thread: when nothing changed, nothing is assigned and nothing is written. True when the lists loaded
    /// (false: another load was running, the fetch failed, or a sign-out came in between).
    @discardableResult
    func loadLibrary(fetch: @escaping @Sendable () async throws -> LibraryAnswer) async -> Bool {
        guard !loading else { return false }
        loading = true
        let generation = libraryGeneration
        // After a sign-out `loading` belongs to the next session's load.
        defer { if generation == libraryGeneration { loading = false } }
        await restoring?.value
        do {
            let answer = try await fetch()
            let oldAlbums = serverAlbums, oldList = artistList, shown = listsShown
            let newList = answer.artists ?? oldList
            let refresh = await Task.detached(priority: .userInitiated) {
                LibraryRefresh.make(oldAlbums: oldAlbums, newAlbums: answer.albums, oldArtists: oldList, newArtists: newList, show: !shown)
            }.value
            guard generation == libraryGeneration else { return false }
            if let d = refresh.albums { store?.send(.albums(d)) }
            if let d = refresh.artists { store?.send(.artists(d)) }
            if let lists = refresh.lists {
                serverAlbums = answer.albums
                artistList = newList
                show(lists)
            }
            Log.library.info("library loaded, \(answer.albums.count, privacy: .public) albums, \(newList?.count ?? 0, privacy: .public) listed artists\(refresh.lists == nil ? ", unchanged" : "", privacy: .public)")
            if libraryError != nil { libraryError = nil }
            if !answered { answered = true }
            return true
        } catch {
            guard generation == libraryGeneration else { return false }
            let e = error.localizedDescription
            if libraryError != e { libraryError = e }
            return false
        }
    }

    /// Sets the lists built off the main thread, in one step each.
    private func show(_ lists: LibraryLists) {
        listsShown = true
        albumsById = lists.albumsById
        albums = lists.albums
        artists = lists.artists
    }

    private func setAlbums(_ all: [Album]) { show(LibraryLists.build(all, artistList: artistList)) }

    func artwork(_ albumId: String) -> Artwork? { albumsById[albumId]?.artworks }

    #if DEBUG
    /// Previews and shot cases: a fixed artist list, no server.
    func design(artists: [LibraryArtist]) { designed = true; self.artists = artists }
    /// Previews and shot cases: a fixed album list (and its artists), no server.
    func design(albums: [Album]) { designed = true; setAlbums(albums) }
    #endif

    func artistCover(_ artistId: String) -> Artwork? {
        artistIndex.byId[artistId]?.cover
    }

    // MARK: Listening history

    /// A track started: the history counts it, and Recently played moves its album to the front.
    func remember(_ track: Track) {
        let now = Date().timeIntervalSince1970
        listening.remember(track, at: now)
        albumOrder.played(track.album.id, at: now)
    }

    /// The whole history changed (cleared, or the server's came in): Recently played is sorted again.
    func historyChanged() { albumOrder.update(albums: albums, played: listening.history.albumPlayed) }
}

/// An artist as the library shows it: grouped from the album list, like the prototype.
struct LibraryArtist: Identifiable, Hashable {
    let id: String
    let name: String
    /// Albums from the album list that credit the artist as an album artist (the artist page's fallback).
    let albums: [Album]
    /// The server's count of every album the artist is credited on, any role and type.
    var releaseCount: Int? = nil
    /// The newest credited album's artwork, from the server's artist list.
    var artwork: Artwork? = nil

    init(id: String, name: String, albums: [Album], releaseCount: Int? = nil, artwork: Artwork? = nil) {
        self.id = id; self.name = name; self.albums = albums; self.releaseCount = releaseCount; self.artwork = artwork
    }

    /// "N releases" from the server's count. An older server without the artist list gives no count; then the album
    /// list's albums are counted.
    var countText: String { plural(releaseCount ?? albums.count, "release") }
    /// The server's artist artwork, or the first album cover.
    var cover: Artwork? { artwork ?? albums.first { $0.artworks != nil }?.artworks }
}

/// The library's lists as the app shows them, built from the server's albums and artist list. Built off the main
/// thread.
struct LibraryLists: Sendable {
    var albums: [Album]
    var albumsById: [String: Album]
    var artists: [LibraryArtist]

    nonisolated static func build(_ all: [Album], artistList: [ArtistListItem]?) -> LibraryLists {
        let albumsById = Dictionary(all.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        var groups: [String: (String, [Album])] = [:]
        for a in all {
            for ar in a.artists {
                groups[ar.id, default: (ar.name, [])].1.append(a)
            }
        }
        let built: [LibraryArtist] = if let artistList {
            artistList.map { LibraryArtist(id: $0.id, name: $0.name, albums: ReleaseOrder.sort(groups[$0.id]?.1 ?? []),
                                           releaseCount: Int($0.releaseCount), artwork: $0.artwork) }
        } else {
            groups.map { id, v in LibraryArtist(id: id, name: v.0, albums: ReleaseOrder.sort(v.1)) }
        }
        return LibraryLists(albums: all.sorted { $0.createdAt > $1.createdAt }, albumsById: albumsById,
                            artists: built.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending })
    }
}

/// What a library load changes: the rows to write, and the lists to show (nil when nothing changed).
struct LibraryRefresh: Sendable {
    var albums: RowDiff<Album>?
    var artists: RowDiff<ArtistListItem>?
    var lists: LibraryLists?

    /// `show`: build the lists even when nothing changed (none are on screen yet).
    nonisolated static func make(oldAlbums: [Album], newAlbums: [Album], oldArtists: [ArtistListItem]?, newArtists: [ArtistListItem]?,
                                 show: Bool = false) -> LibraryRefresh {
        var r = LibraryRefresh()
        if oldAlbums != newAlbums { r.albums = .make(old: oldAlbums, new: newAlbums, id: \.id) }
        if oldArtists != newArtists, let newArtists { r.artists = .make(old: oldArtists ?? [], new: newArtists, id: \.id) }
        if show || oldAlbums != newAlbums || oldArtists != newArtists { r.lists = LibraryLists.build(newAlbums, artistList: newArtists) }
        return r
    }
}
