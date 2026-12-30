import Foundation
import os

/// The library's rows in the app database (Coral.sqlite): play history, album details, the album and artist lists,
/// playlists with their tracks, and the covers kept on the phone.
///
/// The same pattern as `DownloadStore`: one task owns its own connection and reads changes from a stream in the order
/// they were sent, off the main thread. The models on the main actor keep their values in memory and send one small
/// change per action. The first load imports the old JSON files and the `history` default once, then deletes them
/// (`LibraryImport.swift`).
final class LibraryStore: Sendable {
    enum Change: Sendable {
        /// A track started: its play counts, its album's time and the last album.
        case played(Track, at: Double)
        /// Sign out: no history, and no unsent plays.
        case clearHistory
        /// The server's history (albums and artists): for each count the higher number stays.
        case mergeHistory(History)
        /// A play the server doesn't have yet, or more seconds of it.
        case unsentPlay(SavedPlay)
        /// The server has the play with this id, or refused it.
        case removeUnsentPlay(String)
        /// An album page loaded new details.
        case detail(AlbumDetail, opened: Double)
        /// An album page loaded the details it already had.
        case opened(String, at: Double)
        case albums(RowDiff<Album>)
        case artists(RowDiff<ArtistListItem>)
        /// The Playlists tab's list and the favourites summary.
        case playlists([PlaylistSummary], favourites: Components.Schemas.FavoritesSummaryDto?)
        /// An opened or changed playlist with its tracks.
        case playlist(Playlist)
        case removePlaylist(String)
        /// Tracks whose place in Recently modified changed, and the album dates of the whole order.
        case modifiedOrder([String: Int], removed: [String], mark: String)
        /// Covers kept on the phone, by their medium path.
        case pinned([String])
        /// Sign out: albums, artists and album details go. (The pinned covers stay on the phone, and so does the list.)
        case clearLibrary
        /// Sign out: the playlists and the favourites summary go.
        case clearPlaylists
        /// The server's list of tracks hidden from recommendations.
        case hidden(Set<String>)
        /// One track was hidden, or is recommended again.
        case hide(String, Bool)
        /// The tracks in Mixes (nil: none are saved).
        case mixes([Track]?)
        /// A mix with its tracklist.
        case tracklist(Mix)
        case removeTracklist(String)
        /// Sign out: the tracklists go.
        case clearTracklists
        /// Sign out: the hidden tracks go.
        case clearHidden
    }

    /// A row of `UnsentPlays`.
    struct SavedPlay: Sendable {
        var request: Components.Schemas.LogPlayRequest
        var seconds: Int
    }

    struct Loaded: Sendable {
        var history = History()
        /// Oldest first.
        var unsent: [SavedPlay] = []
        var details: [String: AlbumDetail] = [:]
        var albums: [Album] = []
        /// nil when no artist list was ever saved (an older server, or none loaded yet).
        var artists: [ArtistListItem]?
        /// nil when no playlist list was ever saved.
        var playlists: [PlaylistSummary]?
        var favourites: Components.Schemas.FavoritesSummaryDto?
        var playlistDetails: [String: Playlist] = [:]
        var pinned: Set<String> = []
        /// The tracks hidden from recommendations.
        var hidden: Set<String> = []
        /// nil when no list was saved.
        var mixes: [Track]?
        /// The saved tracklists, by their mix's track.
        var tracklists: [String: Mix] = [:]
        /// `ModifiedOrder`'s places and mark.
        var modifiedPlaces: [String: Int] = [:]
        var modifiedMark: String?
    }

    /// For tests: what the writes did.
    struct Stats: Sendable {
        var changes = 0
        var writes = 0
        var writesOnMain = 0
    }

    fileprivate enum Command: Sendable {
        case change(Change)
        case load(CheckedContinuation<Loaded, Never>)
        case prune(keep: Set<String>, before: Double, CheckedContinuation<[String], Never>)
        case flush(CheckedContinuation<Stats, Never>)
        case close(CheckedContinuation<Void, Never>)
    }

    private let input: AsyncStream<Command>.Continuation

    /// The app's store: Coral.sqlite, the old Offline folder and the `history` default.
    static let app = LibraryStore(database: Database.appFile, offline: LibraryStore.offlineDir, defaults: nil)

    static var offlineDir: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "Offline", directoryHint: .isDirectory)
    }

    /// `offline` is the folder the old JSON files are in; `defaults` the suite with the old `history` (nil: standard).
    init(database: URL, offline: URL, defaults: String?) {
        let (stream, input) = AsyncStream.makeStream(of: Command.self)
        self.input = input
        Task.detached(priority: .userInitiated) {
            let owner = LibraryOwner(database: database, offline: offline, defaults: defaults)
            for await c in stream { owner.handle(c) }
        }
    }

    deinit { input.finish() }

    func send(_ c: Change) { input.yield(.change(c)) }

    /// Everything saved, after the changes sent before. The first load opens the database and imports the old files.
    func load() async -> Loaded { await withCheckedContinuation { input.yield(.load($0)) } }

    /// Deletes the album details in no download (`keep`) whose page was last opened before `before`. Returns their ids.
    func prune(keep: Set<String>, before: Double) async -> [String] {
        await withCheckedContinuation { input.yield(.prune(keep: keep, before: before, $0)) }
    }

    /// Waits for the changes sent before (tests).
    func flush() async -> Stats { await withCheckedContinuation { input.yield(.flush($0)) } }

    /// Writes what was sent and closes the connection (tests). Later changes are dropped.
    func close() async { await withCheckedContinuation { input.yield(.close($0)) } }
}

/// The rows a list change touches: new and changed values, values that only moved, and ids that went.
struct RowDiff<T: Sendable>: Sendable {
    struct Row: Sendable {
        var id: String
        var position: Int
        var value: T
    }
    struct Move: Sendable {
        var id: String
        var position: Int
    }
    var upserts: [Row] = []
    var moves: [Move] = []
    var removed: [String] = []

    var isEmpty: Bool { upserts.isEmpty && moves.isEmpty && removed.isEmpty }
}

extension RowDiff where T: Equatable {
    /// What changed from `old` to `new`, each keyed by `id` with its place in the list. Linear.
    static func make(old: [T], new: [T], id: (T) -> String) -> RowDiff {
        var before: [String: (Int, T)] = [:]
        for (i, v) in old.enumerated() { before[id(v)] = (i, v) }
        var d = RowDiff()
        var seen = Set<String>()
        for (i, v) in new.enumerated() {
            let k = id(v)
            guard seen.insert(k).inserted else { continue }
            if let (p, o) = before[k], o == v {
                if p != i { d.moves.append(.init(id: k, position: i)) }
            } else {
                d.upserts.append(.init(id: k, position: i, value: v))
            }
        }
        d.removed = before.keys.filter { !seen.contains($0) }
        return d
    }
}

/// Owns the connection. Only the store's task uses it.
final class LibraryOwner {
    let path: URL
    let offline: URL
    private let defaultsSuite: String?
    /// Where older builds kept the history.
    var defaults: UserDefaults? { defaultsSuite.map { UserDefaults(suiteName: $0) } ?? .standard }
    private var db: Database?
    private var opened = false
    private var stats = LibraryStore.Stats()
    let log = Log.library
    /// Sorted keys, so the same value always gives the same bytes (rows are compared by their bytes).
    let encoder: JSONEncoder = {
        let e = JSONEncoder()
        e.outputFormatting = .sortedKeys
        return e
    }()

    init(database: URL, offline: URL, defaults: String?) { path = database; self.offline = offline; defaultsSuite = defaults }

    fileprivate func handle(_ c: LibraryStore.Command) {
        switch c {
        case .load(let k): k.resume(returning: load())
        case .prune(let keep, let before, let k): k.resume(returning: prune(keep: keep, before: before))
        case .flush(let k):
            stats.changes = db?.totalChanges ?? 0
            k.resume(returning: stats)
        case .close(let k):
            db = nil
            k.resume()
        case .change(let ch):
            // An old history the import couldn't read or remove: a later launch would bring it back.
            if case .clearHistory = ch { defaults?.removeObject(forKey: History.key) }
            guard let db = open() else { return }
            stats.writes += 1
            if pthread_main_np() != 0 { stats.writesOnMain += 1 }
            do { try db.transaction { try write(ch, db) } } catch {
                log.error("write failed: \(String(describing: error), privacy: .public)")
            }
        }
    }

    // MARK: Open

    static let schema = """
        CREATE TABLE IF NOT EXISTS store_version (store TEXT PRIMARY KEY, version INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS played_track (track_id TEXT PRIMARY KEY, plays INTEGER NOT NULL, track BLOB);
        CREATE TABLE IF NOT EXISTS played_album (album_id TEXT PRIMARY KEY, plays INTEGER NOT NULL, last_played REAL);
        CREATE TABLE IF NOT EXISTS played_artist (artist_id TEXT PRIMARY KEY, plays INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS unsent_play (id TEXT PRIMARY KEY, request BLOB NOT NULL, seconds INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS album_detail (album_id TEXT PRIMARY KEY, detail BLOB NOT NULL, opened REAL NOT NULL);
        CREATE TABLE IF NOT EXISTS library_album (album_id TEXT PRIMARY KEY, position INTEGER NOT NULL, album BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS library_artist (artist_id TEXT PRIMARY KEY, position INTEGER NOT NULL, artist BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS playlist_summary (playlist_id TEXT PRIMARY KEY, position INTEGER NOT NULL, summary BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS playlist (playlist_id TEXT PRIMARY KEY, header BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS playlist_entry (
            playlist_id TEXT NOT NULL REFERENCES playlist(playlist_id) ON DELETE CASCADE, entry_id TEXT NOT NULL,
            position INTEGER NOT NULL, entry BLOB NOT NULL, PRIMARY KEY (playlist_id, entry_id));
        CREATE TABLE IF NOT EXISTS pinned_cover (path TEXT PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS hidden_track (track_id TEXT PRIMARY KEY);
        CREATE TABLE IF NOT EXISTS library_mix (track_id TEXT PRIMARY KEY, position INTEGER NOT NULL, track BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS mix_tracklist (track_id TEXT PRIMARY KEY, mix BLOB NOT NULL);
        CREATE TABLE IF NOT EXISTS modified_track (track_id TEXT PRIMARY KEY, position INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS library_value (key TEXT PRIMARY KEY, value BLOB NOT NULL);
        INSERT OR IGNORE INTO store_version (store, version) VALUES ('library', 1);
        """

    /// Opens the database once: creates the tables and imports the old files it finds.
    private func open() -> Database? {
        if opened { return db }
        opened = true
        do {
            let db = try Database(path: path)
            try db.exec(Self.schema)
            // Kept even when an import fails, so this session's changes still land.
            self.db = db
        } catch {
            log.error("open failed: \(String(describing: error), privacy: .public)")
            return nil
        }
        guard let db else { return nil }
        importAll(db)
        return db
    }

    // MARK: Load

    private func load() -> LibraryStore.Loaded {
        guard let db = open() else { return .init() }
        var l = LibraryStore.Loaded()
        do {
            l.history = try loadHistory(db)
            for (blob, seconds) in try db.query("SELECT request, seconds FROM unsent_play ORDER BY rowid", row: { ($0.blob(0), $0.int(1) ?? 0) }) {
                if let blob, let r = SavedJSON.decode(Components.Schemas.LogPlayRequest.self, from: blob) { l.unsent.append(.init(request: r, seconds: seconds)) } else { log.error("unsent play not read") }
            }
            for (id, blob) in try db.query("SELECT album_id, detail FROM album_detail", row: { ($0.text(0) ?? "", $0.blob(1)) }) {
                if let blob, let d = SavedJSON.decode(AlbumDetail.self, from: blob) { l.details[id] = d } else { log.error("album detail \(id, privacy: .public) not read") }
            }
            l.albums = try db.query("SELECT album FROM library_album ORDER BY position") { s in s.blob(0).flatMap { SavedJSON.decode(Album.self, from: $0) } }.compactMap { $0 }
            if try value("artists_saved", db) != nil {
                l.artists = try db.query("SELECT artist FROM library_artist ORDER BY position") { s in s.blob(0).flatMap { SavedJSON.decode(ArtistListItem.self, from: $0) } }.compactMap { $0 }
            }
            if try value("playlists_saved", db) != nil {
                l.playlists = try db.query("SELECT summary FROM playlist_summary ORDER BY position") { s in s.blob(0).flatMap { SavedJSON.decode(PlaylistSummary.self, from: $0) } }.compactMap { $0 }
            }
            l.favourites = try value("favourites", db).flatMap { try? JSONDecoder().decode(Components.Schemas.FavoritesSummaryDto.self, from: $0) }
            var entries: [String: [PlaylistTrack]] = [:]
            for (id, blob) in try db.query("SELECT playlist_id, entry FROM playlist_entry ORDER BY playlist_id, position", row: { ($0.text(0) ?? "", $0.blob(1)) }) {
                if let blob, let e = SavedJSON.decode(PlaylistTrack.self, from: blob) { entries[id, default: []].append(e) }
            }
            for (id, blob) in try db.query("SELECT playlist_id, header FROM playlist", row: { ($0.text(0) ?? "", $0.blob(1)) }) {
                guard let blob, var p = SavedJSON.decode(Playlist.self, from: blob) else { continue }
                p.tracks = entries[id] ?? []
                l.playlistDetails[id] = p
            }
            l.pinned = Set(try db.query("SELECT path FROM pinned_cover") { $0.text(0) ?? "" })
            l.hidden = try hidden(db)
            if try value("mixes_saved", db) != nil {
                l.mixes = try db.query("SELECT track FROM library_mix ORDER BY position") { s in s.blob(0).flatMap { SavedJSON.decode(Track.self, from: $0) } }.compactMap { $0 }
            }
            for (id, place) in try db.query("SELECT track_id, position FROM modified_track", row: { ($0.text(0) ?? "", $0.int(1) ?? 0) }) { l.modifiedPlaces[id] = Int(place) }
            l.modifiedMark = try value("modified_mark", db).map { String(decoding: $0, as: UTF8.self) }
            for (id, blob) in try db.query("SELECT track_id, mix FROM mix_tracklist", row: { ($0.text(0) ?? "", $0.blob(1)) }) {
                if let blob, let m = SavedJSON.decode(Mix.self, from: blob) { l.tracklists[id] = m } else { log.error("tracklist \(id, privacy: .public) not read") }
            }
        } catch {
            log.error("load failed: \(String(describing: error), privacy: .public)")
        }
        return l
    }

    private func hidden(_ db: Database) throws -> Set<String> { Set(try db.query("SELECT track_id FROM hidden_track") { $0.text(0) ?? "" }) }

    private func loadHistory(_ db: Database) throws -> History {
        var h = History()
        for (id, plays, blob) in try db.query("SELECT track_id, plays, track FROM played_track", row: { ($0.text(0) ?? "", $0.int(1) ?? 0, $0.blob(2)) }) {
            if plays > 0 { h.songs[id] = plays }
            if let blob, let t = SavedJSON.decode(Track.self, from: blob) { h.songInfo[id] = t }
        }
        for (id, plays, time) in try db.query("SELECT album_id, plays, last_played FROM played_album", row: { ($0.text(0) ?? "", $0.int(1) ?? 0, $0.double(2)) }) {
            if plays > 0 { h.albums[id] = plays }
            if let time { h.albumPlayed[id] = time }
        }
        for (id, plays) in try db.query("SELECT artist_id, plays FROM played_artist", row: { ($0.text(0) ?? "", $0.int(1) ?? 0) }) where plays > 0 {
            h.artists[id] = plays
        }
        h.lastAlbum = try value("last_album", db).map { String(decoding: $0, as: UTF8.self) }
        return h
    }

    func value(_ key: String, _ db: Database) throws -> Data? {
        try db.query("SELECT value FROM library_value WHERE key = ?", .text(key)) { $0.blob(0) }.first ?? nil
    }

    /// Writes the value only when it changed (the favourites summary comes with every playlist load).
    func setValue(_ key: String, _ data: Data?, _ db: Database) throws {
        guard try value(key, db) != data else { return }
        if let data { try db.run("INSERT OR REPLACE INTO library_value (key, value) VALUES (?, ?)", .text(key), .blob(data)) }
        else { try db.run("DELETE FROM library_value WHERE key = ?", .text(key)) }
    }

    // MARK: Prune

    private func prune(keep: Set<String>, before: Double) -> [String] {
        guard let db = open() else { return [] }
        do {
            let old = try db.query("SELECT album_id FROM album_detail WHERE opened < ?", .double(before)) { $0.text(0) ?? "" }
            let gone = old.filter { !keep.contains($0) }
            guard !gone.isEmpty else { return [] }
            try db.transaction {
                let s = try db.prepare("DELETE FROM album_detail WHERE album_id = ?")
                for id in gone { try s.run([.text(id)]) }
            }
            log.info("pruned \(gone.count) album details")
            return gone
        } catch {
            log.error("prune failed: \(String(describing: error), privacy: .public)")
            return []
        }
    }

    // MARK: Writes

    /// One change, inside a transaction.
    private func write(_ c: LibraryStore.Change, _ db: Database) throws {
        switch c {
        case .played(let t, let time):
            try db.run("""
                INSERT INTO played_track (track_id, plays, track) VALUES (?, 1, ?)
                ON CONFLICT(track_id) DO UPDATE SET plays = plays + 1, track = excluded.track
                """, .text(t.id), .blob(try encoder.encode(t)))
            try db.run("""
                INSERT INTO played_album (album_id, plays, last_played) VALUES (?, 1, ?)
                ON CONFLICT(album_id) DO UPDATE SET plays = plays + 1, last_played = excluded.last_played
                """, .text(t.album.id), .double(time))
            for a in t.artists {
                try db.run("INSERT INTO played_artist (artist_id, plays) VALUES (?, 1) ON CONFLICT(artist_id) DO UPDATE SET plays = plays + 1", .text(a.id))
            }
            try setValue("last_album", Data(t.album.id.utf8), db)
        case .clearHistory:
            try db.exec("""
                DELETE FROM played_track; DELETE FROM played_album; DELETE FROM played_artist; DELETE FROM unsent_play;
                DELETE FROM library_value WHERE key = 'last_album'
                """)
        case .mergeHistory(let h):
            try merge(h, db)
        case .unsentPlay(let p):
            try db.run("INSERT INTO unsent_play (id, request, seconds) VALUES (?, ?, ?) ON CONFLICT(id) DO UPDATE SET seconds = excluded.seconds",
                       .text(p.request.id ?? ""), .blob(try encoder.encode(p.request)), .int(Int64(p.seconds)))
        case .removeUnsentPlay(let id):
            try db.run("DELETE FROM unsent_play WHERE id = ?", .text(id))
        case .detail(let d, let opened):
            try db.run("INSERT OR REPLACE INTO album_detail (album_id, detail, opened) VALUES (?, ?, ?)",
                       .text(d.id), .blob(try encoder.encode(d)), .double(opened))
        case .opened(let id, let time):
            try db.run("UPDATE album_detail SET opened = ? WHERE album_id = ?", .double(time), .text(id))
        case .albums(let diff):
            try apply(diff, table: "library_album", key: "album_id", column: "album", db)
        case .artists(let diff):
            try apply(diff, table: "library_artist", key: "artist_id", column: "artist", db)
            try setValue("artists_saved", Data([1]), db)
        case .playlists(let list, let favourites):
            try sync(list.enumerated().map { (id: $0.element.id, position: $0.offset, blob: try encoder.encode($0.element)) },
                     table: "playlist_summary", key: "playlist_id", column: "summary", db)
            try setValue("playlists_saved", Data([1]), db)
            try setValue("favourites", try favourites.map { try encoder.encode($0) }, db)
        case .playlist(let p):
            try write(p, db)
        case .removePlaylist(let id):
            try db.run("DELETE FROM playlist WHERE playlist_id = ?", .text(id))
            try db.run("DELETE FROM playlist_summary WHERE playlist_id = ?", .text(id))
        case .pinned(let paths):
            let s = try db.prepare("INSERT OR IGNORE INTO pinned_cover (path) VALUES (?)")
            for p in paths { try s.run([.text(p)]) }
        case .modifiedOrder(let places, let removed, let mark):
            let upsert = try db.prepare("INSERT OR REPLACE INTO modified_track (track_id, position) VALUES (?, ?)")
            for (id, place) in places { try upsert.run([.text(id), .int(Int64(place))]) }
            let delete = try db.prepare("DELETE FROM modified_track WHERE track_id = ?")
            for id in removed { try delete.run([.text(id)]) }
            try setValue("modified_mark", Data(mark.utf8), db)
        case .clearLibrary:
            try db.exec("""
                DELETE FROM library_album; DELETE FROM library_artist; DELETE FROM album_detail; DELETE FROM modified_track;
                DELETE FROM library_value WHERE key IN ('artists_saved', 'modified_mark')
                """)
        case .hidden(let ids):
            let stored = try hidden(db)
            for id in ids.subtracting(stored) { try db.run("INSERT INTO hidden_track (track_id) VALUES (?)", .text(id)) }
            for id in stored.subtracting(ids) { try db.run("DELETE FROM hidden_track WHERE track_id = ?", .text(id)) }
        case .hide(let id, true):
            try db.run("INSERT OR IGNORE INTO hidden_track (track_id) VALUES (?)", .text(id))
        case .hide(let id, false):
            try db.run("DELETE FROM hidden_track WHERE track_id = ?", .text(id))
        case .mixes(let list):
            try sync((list ?? []).enumerated().map { (id: $0.element.id, position: $0.offset, blob: try encoder.encode($0.element)) },
                     table: "library_mix", key: "track_id", column: "track", db)
            try setValue("mixes_saved", list.map { _ in Data([1]) }, db)
        case .tracklist(let m):
            try db.run("INSERT OR REPLACE INTO mix_tracklist (track_id, mix) VALUES (?, ?)", .text(m.track.id), .blob(try encoder.encode(m)))
        case .removeTracklist(let id):
            try db.run("DELETE FROM mix_tracklist WHERE track_id = ?", .text(id))
        case .clearTracklists:
            try db.exec("DELETE FROM mix_tracklist")
        case .clearHidden:
            try db.exec("DELETE FROM hidden_track")
        case .clearPlaylists:
            try db.exec("DELETE FROM playlist_entry; DELETE FROM playlist; DELETE FROM playlist_summary; DELETE FROM library_value WHERE key IN ('playlists_saved', 'favourites')")
        }
    }

    private func merge(_ h: History, _ db: Database) throws {
        let album = try db.prepare("""
            INSERT INTO played_album (album_id, plays, last_played) VALUES (?, ?, ?)
            ON CONFLICT(album_id) DO UPDATE SET plays = MAX(plays, excluded.plays),
                last_played = MAX(COALESCE(last_played, 0), COALESCE(excluded.last_played, 0))
            """)
        for (id, n) in h.albums { try album.run([.text(id), .int(Int64(n)), h.albumPlayed[id].map { .double($0) } ?? .null]) }
        let artist = try db.prepare("INSERT INTO played_artist (artist_id, plays) VALUES (?, ?) ON CONFLICT(artist_id) DO UPDATE SET plays = MAX(plays, excluded.plays)")
        for (id, n) in h.artists { try artist.run([.text(id), .int(Int64(n))]) }
        if let last = h.lastAlbum, try value("last_album", db) == nil { try setValue("last_album", Data(last.utf8), db) }
    }

    /// A playlist's header row, and only its entry rows that changed (compared by their bytes).
    func write(_ p: Playlist, _ db: Database) throws {
        var header = p
        header.tracks = []
        let blob = try encoder.encode(header)
        let stored = try db.query("SELECT header FROM playlist WHERE playlist_id = ?", .text(p.id)) { $0.blob(0) }.first ?? nil
        if stored != blob {
            try db.run("INSERT INTO playlist (playlist_id, header) VALUES (?, ?) ON CONFLICT(playlist_id) DO UPDATE SET header = excluded.header",
                       .text(p.id), .blob(blob))
        }
        try sync(p.tracks.map { (id: $0.id, position: Int($0.position), blob: try encoder.encode($0)) },
                 table: "playlist_entry", key: "entry_id", column: "entry", scope: ("playlist_id", p.id), db)
    }

    /// Makes the table's rows (in `scope`) match `rows`: writes only the new and changed ones, and deletes the rest.
    func sync(_ rows: [(id: String, position: Int, blob: Data)], table: String, key: String, column: String,
              scope: (String, String)? = nil, _ db: Database) throws {
        let whereScope = scope.map { " WHERE \($0.0) = ?" } ?? ""
        let scopeValues: [Database.Value] = scope.map { [.text($0.1)] } ?? []
        let s = try db.prepare("SELECT \(key), position, \(column) FROM \(table)\(whereScope)")
        try s.bind(scopeValues)
        var stored: [String: (Int, Data?)] = [:]
        while try s.step() { stored[s.text(0) ?? ""] = (s.int(1) ?? 0, s.blob(2)) }
        let scopeColumn = scope.map { "\($0.0), " } ?? ""
        let scopeMark = scope == nil ? "" : "?, "
        let upsert = try db.prepare("""
            INSERT OR REPLACE INTO \(table) (\(scopeColumn)\(key), position, \(column)) VALUES (\(scopeMark)?, ?, ?)
            """)
        let move = try db.prepare("UPDATE \(table) SET position = ? WHERE \(key) = ?\(scope.map { " AND \($0.0) = ?" } ?? "")")
        var seen = Set<String>()
        for r in rows where seen.insert(r.id).inserted {
            if let (p, b) = stored[r.id], b == r.blob {
                if p != r.position { try move.run([.int(Int64(r.position)), .text(r.id)] + scopeValues) }
            } else {
                try upsert.run(scopeValues + [.text(r.id), .int(Int64(r.position)), .blob(r.blob)])
            }
        }
        let delete = try db.prepare("DELETE FROM \(table) WHERE \(key) = ?\(scope.map { " AND \($0.0) = ?" } ?? "")")
        for id in stored.keys where !seen.contains(id) { try delete.run([.text(id)] + scopeValues) }
    }

    /// A list diff made on the main side: only its rows are written.
    private func apply<T: Encodable>(_ d: RowDiff<T>, table: String, key: String, column: String, _ db: Database) throws {
        let upsert = try db.prepare("INSERT OR REPLACE INTO \(table) (\(key), position, \(column)) VALUES (?, ?, ?)")
        for r in d.upserts { try upsert.run([.text(r.id), .int(Int64(r.position)), .blob(try encoder.encode(r.value))]) }
        let move = try db.prepare("UPDATE \(table) SET position = ? WHERE \(key) = ?")
        for m in d.moves { try move.run([.int(Int64(m.position)), .text(m.id)]) }
        let delete = try db.prepare("DELETE FROM \(table) WHERE \(key) = ?")
        for id in d.removed { try delete.run([.text(id)]) }
    }
}
