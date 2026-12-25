import Foundation
import os

/// The downloads' rows in the app database: each download, its tracks, and the files in the Downloads folder.
///
/// One task owns the database connection and reads changes from a stream in the order they were sent, off the main
/// thread. `Downloads` (on the main actor) keeps the list in memory and sends one small change per action, so a
/// finished track writes one row. The first load imports the old Downloads/index.json once, then deletes it.
final class DownloadStore: Sendable {
    typealias Item = Downloads.Item
    typealias Entry = Downloads.Entry

    /// A file in the Downloads folder: `<track>.<container>`.
    struct File: Hashable, Sendable {
        var track: String
        var container: String
        var size: Int64
    }

    enum Change: Sendable {
        /// A new download, newest first (an earlier copy with the same id is replaced).
        case add(Item)
        /// The server's plan for a download, or what Stop kept of it: its job and tracks.
        case entries(item: String, jobId: String?, [Entry])
        /// One track of a download got a status or an error.
        case mark(item: String, track: String, status: String, error: String?)
        case remove(item: String)
        /// A track taken off the phone, from every download (a download left with no tracks goes too).
        case removeTrack(String)
        case landed(File)
        /// Files taken off the phone: deleted from the folder, with their rows.
        case deleted([File])
        /// Remove all and Sign out: every row, and an index.json still there. The files go after it (`deleteFiles`).
        case clear
        /// `deleteFiles` is done: the files' rows. The downloads listed since stay.
        case clearFiles
    }

    struct Loaded: Sendable {
        var items: [Item] = []
        var files: [File] = []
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
        case flush(CheckedContinuation<Stats, Never>)
        case close(CheckedContinuation<Void, Never>)
    }

    private let input: AsyncStream<Command>.Continuation
    private let folder: URL

    /// The app's store: Coral.sqlite and the Downloads folder.
    static let app = DownloadStore(database: Database.appFile, folder: Downloads.dir)

    init(database: URL, folder: URL) {
        let (stream, input) = AsyncStream.makeStream(of: Command.self)
        self.input = input
        self.folder = folder
        Task.detached(priority: .userInitiated) {
            let owner = Owner(database: database, folder: folder)
            for await c in stream { owner.handle(c) }
        }
    }

    deinit { input.finish() }

    func send(_ c: Change) { input.yield(.change(c)) }

    /// The downloads and files, after the changes sent before. The first load opens the database and imports
    /// index.json.
    func load() async -> Loaded { await withCheckedContinuation { input.yield(.load($0)) } }

    /// Deletes every file of Coral's in the folder, after `clear`. With thousands of files it takes a while, so it runs
    /// beside the changes: a download added meanwhile gets its row at once. Its rows are gone, so the files are known by
    /// their Guids.
    func deleteFiles() async {
        await Task.detached(priority: .userInitiated) { [folder] in
            for f in Owner.coralFiles(folder, listed: []) {
                try? FileManager.default.removeItem(at: folder.appending(path: "\(f.track).\(f.container)"))
            }
        }.value
    }

    /// Waits for the changes sent before.
    func flush() async -> Stats { await withCheckedContinuation { input.yield(.flush($0)) } }

    /// Writes what was sent and closes the connection (tests, before their folder is deleted). Later changes are
    /// dropped.
    func close() async { await withCheckedContinuation { input.yield(.close($0)) } }
}

/// Owns the connection. Only the store's task uses it.
private final class Owner {
    typealias Item = Downloads.Item
    typealias Entry = Downloads.Entry
    typealias File = DownloadStore.File

    private let path: URL
    private let folder: URL
    private var db: Database?
    private var opened = false
    private var stats = DownloadStore.Stats()
    private let log = Log.downloads

    init(database: URL, folder: URL) { path = database; self.folder = folder }

    private var index: URL { folder.appending(path: "index.json") }

    func handle(_ c: DownloadStore.Command) {
        switch c {
        case .load(let k): k.resume(returning: load())
        case .flush(let k):
            stats.changes = db?.totalChanges ?? 0
            k.resume(returning: stats)
        case .close(let k):
            db = nil
            k.resume()
        case .change(let ch):
            // The files go even when the database can't open.
            deleteFiles(for: ch)
            guard let db = open() else { return }
            stats.writes += 1
            if pthread_main_np() != 0 { stats.writesOnMain += 1 }
            do { try write(ch, db) } catch { log.error("write failed: \(String(describing: error), privacy: .public)") }
        }
    }

    // MARK: Open and import

    private static let schema = """
        CREATE TABLE IF NOT EXISTS download_item (
            id TEXT PRIMARY KEY, seq INTEGER NOT NULL, scope TEXT NOT NULL, scope_id TEXT NOT NULL,
            title TEXT NOT NULL, kind TEXT NOT NULL, artist_line TEXT NOT NULL, artwork BLOB,
            quality TEXT NOT NULL, job_id TEXT, added REAL NOT NULL);
        CREATE TABLE IF NOT EXISTS download_entry (
            item_id TEXT NOT NULL REFERENCES download_item(id) ON DELETE CASCADE, position INTEGER NOT NULL,
            track_id TEXT NOT NULL, track BLOB NOT NULL, container TEXT, size INTEGER, status TEXT NOT NULL,
            link TEXT, error TEXT, PRIMARY KEY (item_id, position));
        CREATE INDEX IF NOT EXISTS download_entry_track ON download_entry(track_id);
        CREATE TABLE IF NOT EXISTS download_file (
            track_id TEXT NOT NULL, container TEXT NOT NULL, size INTEGER NOT NULL, PRIMARY KEY (track_id, container));
        """

    /// Opens the database once: creates the tables (user_version 1) and imports an index.json it finds.
    private func open() -> Database? {
        if opened { return db }
        opened = true
        do {
            let db = try Database(path: path)
            try db.exec(Self.schema)
            if db.userVersion < 1 { try db.setUserVersion(1) }
            // Kept even when the import fails, so this session's changes still land.
            self.db = db
        } catch {
            log.error("open failed: \(String(describing: error), privacy: .public)")
            return nil
        }
        guard let db else { return nil }
        do { try importIndex(db) } catch {
            // index.json stays (or was written and not deleted): the next launch imports what is new in it.
            log.error("import failed: \(String(describing: error), privacy: .public)")
        }
        return db
    }

    /// The old list, written into the tables in one transaction, then deleted. A download already in the tables is
    /// kept as it is, so an import that ran before (a launch that ended before the delete) adds nothing twice. An
    /// index.json that can't be read stays, and the import runs again on the next launch.
    private func importIndex(_ db: Database) throws {
        guard let data = try? Data(contentsOf: index) else { return }
        guard let items = SavedJSON.decode([Item].self, from: data) else {
            log.error("index.json not read. File kept.")
            return
        }
        let have = Set(try db.query("SELECT id FROM download_item") { $0.text(0) ?? "" })
        try db.transaction {
            // index.json is newest first: the first item gets the highest number.
            for i in items.reversed() where !have.contains(i.id) { try add(i, db) }
        }
        try FileManager.default.removeItem(at: index)
        log.info("imported \(items.count) downloads from index.json")
    }

    // MARK: Load

    private func load() -> DownloadStore.Loaded {
        guard let db = open() else { return fallback() }
        do {
            let files = try reconcile(db)
            var entries: [String: [Entry]] = [:]
            // A download with a track that can't be read stays out of memory, so no write replaces its rows. A later
            // build that reads it shows it again.
            var unreadable: [String: Int] = [:]
            let decoder = JSONDecoder()
            let rows = try db.query("SELECT item_id, track, container, size, status, link, error FROM download_entry ORDER BY item_id, position") { s -> (String, Entry?) in
                let id = s.text(0) ?? ""
                // As the import: a track saved before a field was added still reads.
                guard let blob = s.blob(1), let track = SavedJSON.decode(Track.self, from: blob) else { return (id, nil) }
                return (id, Entry(track: track, container: s.text(2), size: s.int64(3), status: s.text(4) ?? "Queued", link: s.text(5), error: s.text(6)))
            }
            for (id, e) in rows {
                if let e { entries[id, default: []].append(e) } else { unreadable[id, default: 0] += 1 }
            }
            for (id, n) in unreadable { log.error("download \(id, privacy: .public): \(n) tracks not read. Rows kept.") }
            let items = try db.query("SELECT scope, scope_id, title, kind, artist_line, artwork, quality, job_id, added FROM download_item ORDER BY seq DESC") { s -> Item? in
                guard let scope = s.text(0).flatMap(Item.Scope.init(rawValue:)), let scopeId = s.text(1) else {
                    log.error("a download with scope \(s.text(0) ?? "none", privacy: .public) not read. Row kept.")
                    return nil
                }
                var artwork: Artwork?
                if let blob = s.blob(5) {
                    artwork = try? decoder.decode(Artwork.self, from: blob)
                    // Only the cover is missing; the download still loads.
                    if artwork == nil { log.error("cover of \(scope.rawValue, privacy: .public):\(scopeId, privacy: .public) not read.") }
                }
                var i = Item(scope: scope, scopeId: scopeId, title: s.text(2) ?? "", kind: s.text(3) ?? "", artistLine: s.text(4) ?? "",
                             artwork: artwork, quality: s.text(6) ?? "original",
                             jobId: s.text(7), entries: [], added: Date(timeIntervalSince1970: s.double(8) ?? 0))
                guard unreadable[i.id] == nil else { return nil }
                i.entries = entries[i.id] ?? []
                return i
            }
            return .init(items: items.compactMap { $0 }, files: files)
        } catch {
            log.error("load failed: \(String(describing: error), privacy: .public)")
            return fallback()
        }
    }

    /// With no database, the old list (left in place) and the folder.
    private func fallback() -> DownloadStore.Loaded {
        let items = (try? Data(contentsOf: index)).flatMap { SavedJSON.decode([Item].self, from: $0) } ?? []
        return .init(items: items, files: Self.coralFiles(folder, listed: Set(items.flatMap(\.entries).map(\.track.id))))
    }

    /// The files in the folder, once per launch: a row for each file, and none for a file that's gone (a phone
    /// restored from a backup keeps the database, but the music folder isn't backed up).
    private func reconcile(_ db: Database) throws -> [File] {
        let found = Self.coralFiles(folder, listed: try listedTracks(db))
        let rows = Set(try db.query("SELECT track_id, container, size FROM download_file") { s in
            File(track: s.text(0) ?? "", container: s.text(1) ?? "", size: s.int64(2) ?? 0)
        })
        let now = Set(found)
        if rows != now {
            try db.transaction {
                for f in rows.subtracting(now) { try db.run("DELETE FROM download_file WHERE track_id = ? AND container = ?", .text(f.track), .text(f.container)) }
                for f in now.subtracting(rows) { try landed(f, db) }
            }
        }
        return found
    }

    private func listedTracks(_ db: Database) throws -> Set<String> {
        Set(try db.query("SELECT DISTINCT track_id FROM download_entry") { $0.text(0) ?? "" })
    }

    /// Coral's own files in the folder, "<track id>.<container>": the server's ids are Guids. A listed track counts
    /// too, whatever its id looks like (`deleteFiles` knows only the Guids). Anything else is never counted or deleted.
    static func coralFiles(_ folder: URL, listed: Set<String>) -> [File] {
        listFolder(folder).filter { UUID(uuidString: $0.track) != nil || listed.contains($0.track) }
    }

    private static func listFolder(_ folder: URL) -> [File] {
        let urls = (try? FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.fileSizeKey, .isRegularFileKey],
                                                                 options: [.skipsHiddenFiles])) ?? []
        return urls.compactMap { u in
            let name = u.lastPathComponent
            guard name != "index.json", let dot = name.lastIndex(of: "."),
                  let v = try? u.resourceValues(forKeys: [.fileSizeKey, .isRegularFileKey]), v.isRegularFile == true else { return nil }
            return File(track: String(name[..<dot]), container: String(name[name.index(after: dot)...]), size: Int64(v.fileSize ?? 0))
        }
    }

    // MARK: Writes

    private let encoder = JSONEncoder()

    private func write(_ c: DownloadStore.Change, _ db: Database) throws {
        switch c {
        case .add(let i):
            try db.transaction { try add(i, db) }
        case .entries(let id, let jobId, let entries):
            try db.transaction {
                try db.run("UPDATE download_item SET job_id = ? WHERE id = ?", .textOrNull(jobId), .text(id))
                try db.run("DELETE FROM download_entry WHERE item_id = ?", .text(id))
                try insert(entries, of: id, db)
            }
        case .mark(let id, let track, let status, let error):
            try db.run("UPDATE download_entry SET status = ?, error = ? WHERE item_id = ? AND track_id = ?",
                       .text(status), .textOrNull(error), .text(id), .text(track))
        case .remove(let id):
            try db.run("DELETE FROM download_item WHERE id = ?", .text(id))
        case .removeTrack(let track):
            try db.transaction {
                let ids = try db.query("SELECT DISTINCT item_id FROM download_entry WHERE track_id = ?", .text(track)) { $0.text(0) ?? "" }
                try db.run("DELETE FROM download_entry WHERE track_id = ?", .text(track))
                for id in ids {
                    try db.run("DELETE FROM download_item WHERE id = ? AND NOT EXISTS (SELECT 1 FROM download_entry WHERE item_id = ?)", .text(id), .text(id))
                }
            }
        case .landed(let f):
            try landed(f, db)
        case .deleted(let files):
            try db.transaction {
                for f in files { try db.run("DELETE FROM download_file WHERE track_id = ? AND container = ?", .text(f.track), .text(f.container)) }
            }
        case .clear:
            try db.transaction {
                try db.exec("DELETE FROM download_entry; DELETE FROM download_item; DELETE FROM download_file")
            }
        case .clearFiles:
            try db.run("DELETE FROM download_file")
        }
    }

    /// The folder side of a change: the files it takes off the phone.
    private func deleteFiles(for c: DownloadStore.Change) {
        let fm = FileManager.default
        switch c {
        case .deleted(let files):
            for f in files { try? fm.removeItem(at: folder.appending(path: "\(f.track).\(f.container)")) }
        case .clear:
            // Before the database opens: an old list would only be imported, or come back at a later launch.
            try? fm.removeItem(at: index)
        default: break
        }
    }

    private func landed(_ f: File, _ db: Database) throws {
        try db.run("INSERT OR REPLACE INTO download_file (track_id, container, size) VALUES (?, ?, ?)",
                   .text(f.track), .text(f.container), .int(f.size))
    }

    /// The item as the newest download, with its tracks. Call inside a transaction.
    private func add(_ i: Item, _ db: Database) throws {
        try db.run("DELETE FROM download_item WHERE id = ?", .text(i.id))
        try db.run("""
            INSERT INTO download_item (id, seq, scope, scope_id, title, kind, artist_line, artwork, quality, job_id, added)
            VALUES (?, (SELECT COALESCE(MAX(seq), 0) + 1 FROM download_item), ?, ?, ?, ?, ?, ?, ?, ?, ?)
            """, .text(i.id), .text(i.scope.rawValue), .text(i.scopeId), .text(i.title), .text(i.kind), .text(i.artistLine),
                   .blobOrNull(i.artwork.flatMap { try? encoder.encode($0) }), .text(i.quality), .textOrNull(i.jobId), .double(i.added.timeIntervalSince1970))
        try insert(i.entries, of: i.id, db)
    }

    private func insert(_ entries: [Entry], of id: String, _ db: Database) throws {
        let s = try db.prepare("""
            INSERT INTO download_entry (item_id, position, track_id, track, container, size, status, link, error)
            VALUES (?, ?, ?, ?, ?, ?, ?, ?, ?)
            """)
        for (n, e) in entries.enumerated() {
            try s.run([.text(id), .int(Int64(n)), .text(e.track.id), .blob(try encoder.encode(e.track)), .textOrNull(e.container),
                       .intOrNull(e.size), .text(e.status), .textOrNull(e.link), .textOrNull(e.error)])
        }
    }
}
