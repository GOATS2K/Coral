import Observation
import Synchronization
import XCTest
@testable import Coral

/// Task 387: the history, album details, album and artist lists and playlists in the app database. The old files and
/// the `history` default are imported once and deleted; a change writes only its rows, off the main thread; a
/// foreground refresh with the same library assigns and writes nothing. Each test has its own database, Offline
/// folder and defaults suite.
@MainActor
final class LibraryStoreTests: XCTestCase {
    private var root: URL!
    private var offline: URL { root.appending(path: "Offline", directoryHint: .isDirectory) }
    private var database: URL { root.appending(path: "Coral.sqlite") }
    private var suite: String!
    private var defaults: UserDefaults { UserDefaults(suiteName: suite)! }
    private var stores: [LibraryStore] = []

    override func setUp() async throws {
        root = FileManager.default.temporaryDirectory.appending(path: "LibraryStoreTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: offline, withIntermediateDirectories: true)
        suite = "app.coral.ios.tests.library.\(UUID().uuidString)"
    }

    override func tearDown() async throws {
        for s in stores { await s.close() }
        stores = []
        UserDefaults.standard.removePersistentDomain(forName: suite)
        try? FileManager.default.removeItem(at: root)
    }

    private func store() -> LibraryStore {
        let s = LibraryStore(database: database, offline: offline, defaults: suite)
        stores.append(s)
        return s
    }

    /// Closes the store, and opens a new one on the same files (a relaunch).
    private func relaunch(_ s: LibraryStore) async -> LibraryStore {
        await s.close()
        return store()
    }

    // MARK: Fixtures

    nonisolated private static func track(_ n: Int, album: String = "al1", artists: [String] = ["ar1"]) -> Track {
        var t = LocalFallbackTests.track(n)
        // What SavedJSON fills in for a track saved without it, so an old file reads back the same.
        t.sortIndex = Int32(n)
        t.album = .init(id: album, name: "Album \(album)")
        t.artists = artists.map { .init(id: $0, name: $0, favorited: false, role: .main) }
        return t
    }

    nonisolated static func album(_ id: String, name: String? = nil, created: Double = 0) -> Album {
        Album(id: id, name: name ?? "Album \(id)", artists: [.init(id: "ar1", name: "ar1", favorited: false)], releaseYear: 2021,
              createdAt: Date(timeIntervalSince1970: created), favorited: false)
    }

    nonisolated private static func detail(_ id: String, tracks: [Int]) -> AlbumDetail {
        let a = album(id)
        return AlbumDetail(id: id, name: a.name, artists: a.artists, _type: a._type, releaseYear: a.releaseYear, artworks: nil,
                           createdAt: a.createdAt, favorited: false, genres: [], tracks: tracks.map { track($0, album: id) })
    }

    nonisolated private static func artist(_ id: String, name: String? = nil, releases: Int32 = 1) -> ArtistListItem {
        ArtistListItem(id: id, name: name ?? id, favorited: false, releaseCount: releases)
    }

    nonisolated private static func playlist(_ id: String, entries: [(String, Int)], name: String = "Late night") -> Playlist {
        let e = entries.enumerated().map { i, x in
            PlaylistTrack(id: x.0, position: Int32(i), addedAt: Date(timeIntervalSince1970: 0), track: track(x.1))
        }
        return Playlist(id: id, name: name, description: "", trackCount: Int32(e.count), durationInSeconds: 0, artworks: [],
                        createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0), tracks: e)
    }

    nonisolated private static func summary(_ id: String, name: String = "Late night") -> PlaylistSummary {
        PlaylistSummary(id: id, name: name, description: "", trackCount: 0, durationInSeconds: 0, artworks: [],
                        createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0))
    }

    /// `value` as an older build wrote it: without `sortIndex` and `genres` (task 152).
    private func writeOld(_ value: some Encodable, to name: String) throws {
        func strip(_ v: Any) -> Any {
            if let a = v as? [Any] { return a.map(strip) }
            guard let d = v as? [String: Any] else { return v }
            return d.filter { $0.key != "sortIndex" && $0.key != "genres" }.mapValues(strip)
        }
        let object = try JSONSerialization.jsonObject(with: JSONEncoder().encode(value))
        try JSONSerialization.data(withJSONObject: strip(object)).write(to: offline.appending(path: name))
    }

    private func exists(_ name: String) -> Bool { FileManager.default.fileExists(atPath: offline.appending(path: name).path) }

    // MARK: Imports, one per store

    func testDetailsJsonIsImportedOnceAndDeleted() async throws {
        let details = ["al1": Self.detail("al1", tracks: [1, 2]), "al2": Self.detail("al2", tracks: [3])]
        try writeOld(details, to: "details.json")
        let s = store()
        let l = await s.load()
        XCTAssertEqual(l.details, details, "the same details, with sortIndex and genres filled as before")
        XCTAssertEqual(l.details["al1"]?.tracks.map(\.sortIndex), [1, 2])
        XCTAssertFalse(exists("details.json"))
        // A relaunch imports nothing and loads the same.
        let again = await relaunch(s)
        let l2 = await again.load()
        do { let v = await again.flush().changes; XCTAssertEqual(v, 0, "nothing imported twice") }
        XCTAssertEqual(l2.details, details)
    }

    func testPlaylistsJsonIsImportedOnceAndDeleted() async throws {
        // Entries out of order and a track twice, as a playlist can hold it.
        var p = Self.playlist("p1", entries: [("e1", 1), ("e2", 2), ("e3", 1)])
        p.tracks[0].position = 2; p.tracks[2].position = 0
        let favourites = Components.Schemas.FavoritesSummaryDto(tracks: 3, albums: 1, artists: 2)
        try writeOld(Playlists.Saved(list: [Self.summary("p1"), Self.summary("p2", name: "Gym")], favourites: favourites, details: ["p1": p]),
                     to: "playlists.json")
        let s = store()
        let l = await s.load()
        XCTAssertEqual(l.playlists?.map(\.id), ["p1", "p2"])
        XCTAssertEqual(l.favourites, favourites)
        XCTAssertEqual(l.playlistDetails["p1"]?.tracks.map(\.id), ["e3", "e2", "e1"], "in position order")
        XCTAssertEqual(l.playlistDetails["p1"]?.tracks.map(\.track.id), ["t1", "t2", "t1"])
        XCTAssertEqual(l.playlistDetails["p1"]?.name, "Late night")
        XCTAssertFalse(exists("playlists.json"))
        let l2 = await relaunch(s).load()
        XCTAssertEqual(l2.playlistDetails, l.playlistDetails)
        XCTAssertEqual(l2.playlists, l.playlists)
    }

    func testAlbumsAndArtistsJsonAreImportedOnceAndDeleted() async throws {
        // Two albums with the same date keep the saved order.
        let albums = [Self.album("b", created: 5), Self.album("a", created: 5), Self.album("c", created: 1)]
        let artists = [Self.artist("ar2", name: "Burial"), Self.artist("ar1", name: "Burial")]
        try JSONEncoder().encode(albums).write(to: offline.appending(path: "albums.json"))
        try JSONEncoder().encode(artists).write(to: offline.appending(path: "artists.json"))
        let s = store()
        let l = await s.load()
        XCTAssertEqual(l.albums, albums)
        XCTAssertEqual(l.artists, artists)
        XCTAssertFalse(exists("albums.json"))
        XCTAssertFalse(exists("artists.json"))
        XCTAssertFalse(FileManager.default.fileExists(atPath: offline.path), "the empty Offline folder goes")
        let l2 = await relaunch(s).load()
        XCTAssertEqual(l2.albums, albums)
        XCTAssertEqual(l2.artists, artists)
    }

    func testNoArtistsFileLoadsNoArtistList() async {
        let l = await store().load()
        XCTAssertNil(l.artists, "an older server's state: the album artists are used")
        XCTAssertNil(l.playlists)
    }

    func testHistoryDefaultIsImportedOnceAndRemoved() async throws {
        // As older builds saved it: counts keyed by UUID (carried over lowercased), and a song whose details don't
        // decode (its count stays). Newer: songs, album times.
        let old = "{\"albums\":[\"0F8A7B2C-1D3E-4F50-8A6B-7C8D9E0F1A2B\",3],\"artists\":[\"6C1D2E3F-4A5B-4C6D-8E7F-901A2B3C4D5E\",5],"
            + "\"lastAlbum\":\"0F8A7B2C-1D3E-4F50-8A6B-7C8D9E0F1A2B\",\"songs\":{\"t1\":4,\"t9\":2},"
            + "\"songInfo\":{\"t1\":\(String(decoding: try JSONEncoder().encode(Self.track(1)), as: UTF8.self))},"
            + "\"albumPlayed\":{\"0f8a7b2c-1d3e-4f50-8a6b-7c8d9e0f1a2b\":42}}"
        defaults.set(Data(old.utf8), forKey: "history")
        let album = "0f8a7b2c-1d3e-4f50-8a6b-7c8d9e0f1a2b", artist = "6c1d2e3f-4a5b-4c6d-8e7f-901a2b3c4d5e"
        let s = store()
        let h = await s.load().history
        XCTAssertEqual(h.albums, [album: 3])
        XCTAssertEqual(h.artists, [artist: 5])
        XCTAssertEqual(h.lastAlbum, album)
        XCTAssertEqual(h.songs, ["t1": 4, "t9": 2])
        XCTAssertEqual(h.songInfo["t1"], Self.track(1))
        XCTAssertEqual(h.albumPlayed, [album: 42])
        XCTAssertNil(defaults.data(forKey: "history"), "the default is removed")
        // The same history from what the old code decoded.
        let decoded = try JSONDecoder().decode(History.self, from: SavedJSON.upgrade(Data(old.utf8)))
        XCTAssertEqual(h.albums, decoded.albums); XCTAssertEqual(h.artists, decoded.artists); XCTAssertEqual(h.songs, decoded.songs)
        let h2 = await relaunch(s).load().history
        XCTAssertEqual(h2.songs, h.songs)
        XCTAssertEqual(h2.lastAlbum, album)
    }

    func testFilesThatCantBeReadAreKept() async throws {
        for name in ["details.json", "playlists.json", "albums.json", "artists.json"] {
            try Data("not json".utf8).write(to: offline.appending(path: name))
        }
        defaults.set(Data("not json".utf8), forKey: "history")
        let l = await store().load()
        XCTAssertTrue(l.details.isEmpty)
        XCTAssertTrue(l.albums.isEmpty)
        XCTAssertNil(l.playlists)
        XCTAssertTrue(l.history.songs.isEmpty)
        for name in ["details.json", "playlists.json", "albums.json", "artists.json"] { XCTAssertTrue(exists(name), name) }
        XCTAssertNotNil(defaults.data(forKey: "history"))
    }

    func testRowsAlreadyInTheDatabaseWin() async throws {
        let s = store()
        _ = await s.load()
        s.send(.albums(.make(old: [], new: [Self.album("new")], id: \.id)))
        s.send(.detail(Self.detail("al1", tracks: [1, 2, 3]), opened: 100))
        s.send(.played(Self.track(1), at: 50))
        _ = await s.flush()
        await s.close()
        // An older build ran in between and wrote its files again.
        try FileManager.default.createDirectory(at: offline, withIntermediateDirectories: true)
        try JSONEncoder().encode([Self.album("old")]).write(to: offline.appending(path: "albums.json"))
        try JSONEncoder().encode(["al1": Self.detail("al1", tracks: [1]), "al2": Self.detail("al2", tracks: [4])]).write(to: offline.appending(path: "details.json"))
        var h = History(); h.songs = ["t1": 9]; h.songInfo = ["t1": Self.track(1)]
        defaults.set(try JSONEncoder().encode(h), forKey: "history")
        let l = await store().load()
        XCTAssertEqual(l.albums.map(\.id), ["new"])
        XCTAssertEqual(l.details["al1"]?.tracks.count, 3, "the newer row stays")
        XCTAssertEqual(l.details["al2"]?.tracks.count, 1, "a new one is added")
        XCTAssertEqual(l.history.songs, ["t1": 1])
        XCTAssertFalse(exists("albums.json"))
    }

    // MARK: Rows per change

    func testEachChangeWritesOnlyItsRowsOffTheMainThread() async {
        let s = store()
        _ = await s.load()
        var before = await s.flush().changes
        func changed() async -> Int { let n = await s.flush().changes; defer { before = n }; return n - before }

        s.send(.played(Self.track(1, album: "al1", artists: ["ar1", "ar2"]), at: 10))
        do { let v = await changed(); XCTAssertEqual(v, 5, "the track, its album, its two artists' counts and the last album") }
        do { let v = await changed(); XCTAssertEqual(v, 0, "nothing else") }
        s.send(.detail(Self.detail("al1", tracks: [1, 2]), opened: 10))
        do { let v = await changed(); XCTAssertEqual(v, 1) }
        s.send(.opened("al1", at: 20))
        do { let v = await changed(); XCTAssertEqual(v, 1) }

        let albums = (0..<200).map { Self.album("a\($0)") }
        s.send(.albums(.make(old: [], new: albums, id: \.id)))
        do { let v = await changed(); XCTAssertEqual(v, 200) }
        var renamed = albums
        renamed[7].name = "Renamed"
        s.send(.albums(.make(old: albums, new: renamed, id: \.id)))
        do { let v = await changed(); XCTAssertEqual(v, 1, "one changed album, one row") }

        let p = Self.playlist("p1", entries: (0..<50).map { ("e\($0)", $0) })
        s.send(.playlist(p))
        do { let v = await changed(); XCTAssertEqual(v, 51) }
        var edited = p
        edited.tracks[3].track.title = "New title"
        s.send(.playlist(edited))
        do { let v = await changed(); XCTAssertEqual(v, 1, "only the changed entry") }
        s.send(.playlist(edited))
        do { let v = await changed(); XCTAssertEqual(v, 0, "the same playlist writes nothing") }
        let favourites = Components.Schemas.FavoritesSummaryDto(tracks: 1, albums: 0, artists: 0)
        s.send(.playlists([Self.summary("p1")], favourites: favourites))
        do { let v = await changed(); XCTAssertEqual(v, 3, "the summary, the saved mark and the favourites") }
        s.send(.playlists([Self.summary("p1")], favourites: favourites))
        do { let v = await changed(); XCTAssertEqual(v, 0, "the same list writes nothing") }
        do { let v = await s.flush().writesOnMain; XCTAssertEqual(v, 0) }
    }

    func testListDiff() {
        let old = ["a", "b", "c", "d"].map { Self.album($0) }
        var new = [Self.album("b"), Self.album("a"), Self.album("c", name: "C2"), Self.album("e")]
        let d = RowDiff.make(old: old, new: new, id: \.id)
        XCTAssertEqual(d.upserts.map(\.id), ["c", "e"])
        XCTAssertEqual(d.moves.map(\.id), ["b", "a"])
        XCTAssertEqual(d.removed, ["d"])
        new = old
        XCTAssertTrue(RowDiff.make(old: old, new: new, id: \.id).isEmpty)
    }

    /// Albums saved before the app read release dates load as they are, and the next refresh writes the dates.
    func testARefreshAddsReleaseDatesToSavedAlbums() async {
        let s = store()
        _ = await s.load()
        s.send(.albums(.make(old: [], new: [Self.album("x"), Self.album("y")], id: \.id)))
        let second = await relaunch(s)
        let saved = await second.load().albums
        XCTAssertEqual(saved.map(\.releaseDate), [nil, nil])
        var fresh = saved
        fresh[0].releaseDate = "2021-05-14"
        let diff = RowDiff.make(old: saved, new: fresh, id: \.id)
        XCTAssertEqual(diff.upserts.map(\.id), ["x"])
        second.send(.albums(diff))
        let l = await relaunch(second).load()
        XCTAssertEqual(l.albums.map(\.releaseDate), ["2021-05-14", nil])
    }

    // MARK: Relaunch, prune, pins

    func testARelaunchLoadsWhatWasWritten() async {
        let s = store()
        _ = await s.load()
        s.send(.played(Self.track(1), at: 10))
        s.send(.played(Self.track(1), at: 20))
        s.send(.played(Self.track(2, album: "al2", artists: ["ar2"]), at: 30))
        s.send(.detail(Self.detail("al1", tracks: [1]), opened: 1))
        s.send(.albums(.make(old: [], new: [Self.album("x"), Self.album("y")], id: \.id)))
        s.send(.artists(.make(old: [], new: [Self.artist("ar1")], id: \.id)))
        let favourites = Components.Schemas.FavoritesSummaryDto(tracks: 1, albums: 0, artists: 0)
        s.send(.playlists([Self.summary("p1"), Self.summary("p2")], favourites: favourites))
        s.send(.playlist(Self.playlist("p1", entries: [("e1", 1), ("e2", 1)])))
        s.send(.playlist(Self.playlist("p2", entries: [("f1", 3)])))
        s.send(.removePlaylist("p2"))
        s.send(.pinned(["/art/1/medium"]))
        let l = await relaunch(s).load()
        XCTAssertEqual(l.history.songs, ["t1": 2, "t2": 1])
        XCTAssertEqual(l.history.albums, ["al1": 2, "al2": 1])
        XCTAssertEqual(l.history.artists, ["ar1": 2, "ar2": 1])
        XCTAssertEqual(l.history.albumPlayed, ["al1": 20, "al2": 30])
        XCTAssertEqual(l.history.lastAlbum, "al2")
        XCTAssertEqual(l.history.songInfo["t2"], Self.track(2, album: "al2", artists: ["ar2"]))
        XCTAssertEqual(l.details.keys.sorted(), ["al1"])
        XCTAssertEqual(l.albums.map(\.id), ["x", "y"])
        XCTAssertEqual(l.artists?.map(\.id), ["ar1"])
        XCTAssertEqual(l.playlists?.map(\.id), ["p1"])
        XCTAssertEqual(l.favourites, favourites)
        XCTAssertEqual(l.playlistDetails.keys.sorted(), ["p1"])
        XCTAssertEqual(l.playlistDetails["p1"]?.tracks.map(\.id), ["e1", "e2"])
        XCTAssertEqual(l.pinned, ["/art/1/medium"])
    }

    func testA401ClearsTheLibraryAndKeepsTheHistory() async {
        let s = store()
        _ = await s.load()
        s.send(.played(Self.track(1), at: 10))
        s.send(.detail(Self.detail("al1", tracks: [1]), opened: 1))
        s.send(.albums(.make(old: [], new: [Self.album("x")], id: \.id)))
        s.send(.artists(.make(old: [], new: [Self.artist("ar1")], id: \.id)))
        s.send(.playlists([Self.summary("p1")], favourites: nil))
        s.send(.playlist(Self.playlist("p1", entries: [("e1", 1)])))
        s.send(.clearLibrary)
        s.send(.clearPlaylists)
        let l = await relaunch(s).load()
        XCTAssertTrue(l.details.isEmpty); XCTAssertTrue(l.albums.isEmpty); XCTAssertNil(l.artists)
        XCTAssertNil(l.playlists); XCTAssertTrue(l.playlistDetails.isEmpty)
        XCTAssertEqual(l.history.songs, ["t1": 1])
    }

    /// Also an old `history` default that can't be read, so no later build brings it back.
    func testClearingTheHistory() async throws {
        defaults.set(Data("no history".utf8), forKey: History.key)
        let s = store()
        s.send(.played(Self.track(1), at: 10))
        let before = await s.load()
        XCTAssertEqual(before.history.songs, ["t1": 1])
        s.send(.clearHistory)
        let l = await relaunch(s).load()
        XCTAssertTrue(l.history.songs.isEmpty); XCTAssertTrue(l.history.albums.isEmpty); XCTAssertTrue(l.history.artists.isEmpty)
        XCTAssertNil(l.history.lastAlbum)
        XCTAssertNil(defaults.data(forKey: History.key))
    }

    /// On a new phone both stores open the new database at the same moment. Neither may fail: it would save nothing until
    /// the next launch.
    func testBothStoresOpenANewDatabaseAtOnce() async {
        for n in 0..<25 {
            let file = root.appending(path: "New-\(n).sqlite")
            let downloads = DownloadStore(database: file, folder: root)
            let library = LibraryStore(database: file, offline: offline, defaults: suite)
            library.send(.played(Self.track(1), at: 10))
            async let first = downloads.load()
            async let second = library.load()
            let (_, l) = await (first, second)
            XCTAssertEqual(l.history.songs, ["t1": 1], "database \(n)")
            let writes = await downloads.flush().writes
            downloads.send(.landed(.init(track: "t1", container: "flac", size: 1)))
            let after = await downloads.flush().writes
            XCTAssertEqual(after, writes + 1, "database \(n)")
            await downloads.close()
            await library.close()
        }
    }

    func testPruneKeepsDownloadedAndRecentAlbums() async {
        let s = store()
        _ = await s.load()
        let day = 86_400.0, now = 1_000 * day
        s.send(.detail(Self.detail("old", tracks: [1]), opened: now - 100 * day))
        s.send(.detail(Self.detail("old-downloaded", tracks: [2]), opened: now - 400 * day))
        s.send(.detail(Self.detail("recent", tracks: [3]), opened: now - 1 * day))
        let gone = await s.prune(keep: ["old-downloaded"], before: now - OfflineLibrary.keepUnopened)
        XCTAssertEqual(gone, ["old"])
        do { let v = await s.load().details.keys.sorted(); XCTAssertEqual(v, ["old-downloaded", "recent"]) }
    }

    func testAPruneLeavesAnAlbumOpenedSinceLaunchInMemory() async {
        let s = store()
        _ = await s.load()
        s.send(.detail(Self.detail("old", tracks: [1]), opened: 0))
        let app = AppModel(store: nil)
        let lib = OfflineLibrary(store: s)
        lib.app = app
        lib.apply(details: await s.load().details, pinned: [])
        await lib.prune(now: OfflineLibrary.keepUnopened + 10)
        XCTAssertNil(lib.details["old"], "pruned in memory too")
        // Opened again after the prune was asked for: it stays.
        s.send(.detail(Self.detail("old2", tracks: [1]), opened: 0))
        lib.apply(details: await s.load().details, pinned: [])
        lib.save(Self.detail("old2", tracks: [1]))
        await lib.prune(now: OfflineLibrary.keepUnopened + 10)
        XCTAssertNotNil(lib.details["old2"])
        do { let v = await s.load().details["old2"]; XCTAssertNotNil(v, "its open moved its time") }
    }

    func testCoversAlreadyKeptAreNotFetchedAgain() async {
        let s = store()
        _ = await s.load()
        let lib = OfflineLibrary(store: s)
        let pins = Counter()
        func art(_ n: Int) -> Artwork { Artwork(small: "/a/\(n)/s", medium: "/a/\(n)/m", original: "/a/\(n)/o", colors: []) }
        let url = { (p: String) in URL(string: "https://coral\(p)") }
        await lib.pin([art(1), art(2), art(1)], url: url) { _ in pins.add(); return true }
        XCTAssertEqual(pins.value, 6, "three sizes of each cover, once")
        await lib.pin([art(1), art(2)], url: url) { _ in pins.add(); return true }
        XCTAssertEqual(pins.value, 6, "a second sync fetches nothing")
        // A new download: only its cover. One that fails is tried again.
        await lib.pin([art(1), art(2), art(3)], url: url) { u in pins.add(); return !u.path.hasSuffix("/o") }
        XCTAssertEqual(pins.value, 9)
        await lib.pin([art(3)], url: url) { _ in pins.add(); return true }
        XCTAssertEqual(pins.value, 12)
        // A relaunch knows what's kept.
        let l = await relaunch(s).load()
        XCTAssertEqual(l.pinned, ["/a/1/m", "/a/2/m", "/a/3/m"])
    }

    // MARK: Foreground refresh

    func testAForegroundWithTheSameLibraryAssignsAndWritesNothing() async {
        let s = store()
        let app = AppModel(store: s)
        let albums = (0..<50).map { Self.album("a\($0)", created: Double($0)) }
        let artists = [Self.artist("ar1", name: "Burial", releases: 50)]
        let answer = AppModel.LibraryAnswer(albums: albums, artists: artists)
        await app.loadLibrary { answer }
        XCTAssertEqual(app.albums.count, 50)
        XCTAssertEqual(app.artists.map(\.id), ["ar1"])
        let writes = await s.flush().writes

        let changed = Flag()
        withObservationTracking {
            _ = app.albums; _ = app.albumsById; _ = app.artists; _ = app.libraryError
            _ = app.artistIndex.all; _ = app.artistIndex.byId; _ = app.albumOrder.all; _ = app.albumOrder.playedChanges
            _ = app.listening.rankedArtists; _ = app.listening.history; _ = app.offlineLibrary.details; _ = app.playlists.list
        } onChange: { changed.set() }
        await app.loadLibrary { answer }
        XCTAssertFalse(changed.value, "the same library redraws nothing")
        do { let v = await s.flush().writes; XCTAssertEqual(v, writes, "and writes nothing") }

        // One new album: assigned, and one row written.
        let before = await s.flush().changes
        await app.loadLibrary { .init(albums: albums + [Self.album("new", created: 99)], artists: artists) }
        XCTAssertTrue(changed.value)
        XCTAssertEqual(app.albums.first?.id, "new")
        do { let v = await s.flush().changes - before; XCTAssertEqual(v, 1) }
    }

    /// The saved rows are what the first load compares with, shown or not: the same answer shows the lists and
    /// writes nothing.
    func testTheFirstLoadComparesWithTheSavedRows() async {
        let s = store()
        _ = await s.load()
        let albums = (0..<20).map { Self.album("a\($0)", created: Double($0)) }
        let artists = [Self.artist("ar1", name: "Burial")]
        s.send(.albums(.make(old: [], new: albums, id: \.id)))
        s.send(.artists(.make(old: [], new: artists, id: \.id)))
        let writes = await s.flush().writes
        let app = AppModel(store: s)
        await app.loadLibrary { .init(albums: albums, artists: artists) }
        XCTAssertEqual(app.albums.count, 20)
        XCTAssertEqual(app.artists.map(\.id), ["ar1"])
        do { let v = await s.flush().writes; XCTAssertEqual(v, writes, "the same rows are not written again") }
    }

    /// Only a load that reached the server says so (loadLibrary then syncs covers and details, and recommendations).
    func testOnlyASuccessfulLoadReportsSuccess() async {
        struct Down: Error {}
        let app = AppModel(store: nil)
        let failed = await app.loadLibrary { throw Down() }
        XCTAssertFalse(failed)
        XCTAssertNotNil(app.libraryError)
        let ok = await app.loadLibrary { .init(albums: [Self.album("a")], artists: nil) }
        XCTAssertTrue(ok)
        XCTAssertNil(app.libraryError)
    }

    /// A sign-out while the saved library loads: the old account's lists are not shown, and the next sign-in's load
    /// writes every row again (the sign-out deleted them).
    func testASignOutDuringTheLaunchLoadKeepsNothingOfTheOldLists() async {
        let s = store()
        _ = await s.load()
        let albums = (0..<10).map { Self.album("a\($0)", created: Double($0)) }
        s.send(.albums(.make(old: [], new: albums, id: \.id)))
        s.send(.playlists([Self.summary("p1")], favourites: nil))
        _ = await s.flush()
        let app = AppModel(store: s)
        // The restore task runs up to its load (the load is asked first), then the sign-out comes.
        await Task.yield()
        app.forgetLibrary()
        await app.loadLibrary { .init(albums: albums, artists: nil) }
        XCTAssertEqual(app.albums.count, 10)
        XCTAssertNil(app.playlists.list, "the old account's playlists stay gone")
        let l = await s.load()
        XCTAssertEqual(l.albums.map(\.id), albums.map(\.id), "every album row is written again")
    }

    // MARK: Tracks hidden from recommendations

    func testHiddenTracksComeBackAfterARelaunchAndFollowEachChange() async {
        let s = store()
        s.send(.hidden(["t1", "t2"]))
        let before = await s.flush().changes
        s.send(.hidden(["t1", "t2"]))
        do { let v = await s.flush().changes; XCTAssertEqual(v, before, "the same list writes no row") }
        s.send(.hidden(["t2", "t3"]))
        do { let v = await s.flush().changes - before; XCTAssertEqual(v, 2, "one row in, one row out") }
        s.send(.hide("t4", true))
        s.send(.hide("t2", false))
        // A launch with no server.
        let app = AppModel(store: await relaunch(s))
        await app.catalog.restoring?.value
        XCTAssertEqual(app.recommendations.hidden, ["t3", "t4"])
    }

    func testTheServersHiddenTracksWinOverTheSavedOnes() async {
        let s = store()
        s.send(.hidden(["old"]))
        let app = AppModel(store: s)
        app.recommendations.sync(["new"])
        await app.catalog.restoring?.value
        XCTAssertEqual(app.recommendations.hidden, ["new"])
        let l = await s.load()
        XCTAssertEqual(l.hidden, ["new"])
    }

    func testSignOutClearsTheHiddenTracks() async {
        let s = store()
        s.send(.hidden(["t1"]))
        // It comes while the launch still loads.
        let app = AppModel(store: s)
        await Task.yield()
        app.recommendations.reset()
        app.forgetLibrary()
        await app.catalog.restoring?.value
        XCTAssertTrue(app.recommendations.hidden.isEmpty)
        let l = await s.load()
        XCTAssertTrue(l.hidden.isEmpty)
    }

    // MARK: Mixes

    func testMixesComeBackAfterARelaunchUntilSignOut() async {
        let s = store()
        s.send(.mixes([Self.track(1), Self.track(2), Self.track(3)]))
        let before = await s.flush().changes
        s.send(.mixes([Self.track(1), Self.track(2)]))
        do { let v = await s.flush().changes - before; XCTAssertEqual(v, 1, "only the row that went") }
        let again = await relaunch(s)
        let app = AppModel(store: again)
        await app.catalog.restoring?.value
        XCTAssertEqual(app.mixes.list?.map(\.id), ["t1", "t2"])
        app.forgetLibrary()
        XCTAssertNil(app.mixes.list)
        let l = await again.load()
        XCTAssertNil(l.mixes)
    }

    func testTracklistsComeBackAfterARelaunchUntilSignOut() async {
        let s = store()
        let mix = MixDesign.mix(tunes: MixDesign.tunes)
        s.send(.tracklist(mix))
        s.send(.tracklist(MixDesign.mix(of: MixDesign.track("other", "Other"))))
        s.send(.removeTracklist("other"))
        let again = await relaunch(s)
        let app = AppModel(store: again)
        await app.catalog.restoring?.value
        XCTAssertEqual(app.tracklists.mixes, [mix.track.id: mix])
        XCTAssertEqual(app.tracklists.track(mix.track.id)?.title, "Summer Mix")
        app.forgetLibrary()
        XCTAssertTrue(app.tracklists.mixes.isEmpty)
        let l = await again.load()
        XCTAssertTrue(l.tracklists.isEmpty)
    }

    func testAFailedArtistListKeepsTheLastOne() async {
        let app = AppModel(store: nil)
        let artists = [Self.artist("ar1", name: "Burial", releases: 3)]
        await app.loadLibrary { .init(albums: [Self.album("a")], artists: artists) }
        await app.loadLibrary { .init(albums: [Self.album("a")], artists: nil) }
        XCTAssertEqual(app.artists.first?.releaseCount, 3)
    }
}

private final class Flag: Sendable {
    private let atomic = Atomic(false)
    var value: Bool { atomic.load(ordering: .relaxed) }
    func set() { atomic.store(true, ordering: .relaxed) }
}

private final class Counter: Sendable {
    private let atomic = Atomic(0)
    var value: Int { atomic.load(ordering: .relaxed) }
    func add() { atomic.add(1, ordering: .relaxed) }
}
