import Foundation
import SQLite3

/// The app's SQLite database (Application Support/Coral.sqlite), through the `sqlite3` that ships with iOS.
///
/// One connection, used by one owner at a time (DownloadStore's write loop). Not thread safe on its own: only the
/// task that opened it uses it.
final class Database {
    struct Failure: Error, CustomStringConvertible {
        var description: String
    }

    static var appFile: URL {
        FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "Coral.sqlite")
    }

    private let db: OpaquePointer

    init(path: URL) throws {
        try FileManager.default.createDirectory(at: path.deletingLastPathComponent(), withIntermediateDirectories: true)
        var h: OpaquePointer?
        let flags = SQLITE_OPEN_READWRITE | SQLITE_OPEN_CREATE | SQLITE_OPEN_NOMUTEX
        guard sqlite3_open_v2(path.path, &h, flags, nil) == SQLITE_OK, let h else {
            let msg = h.map { String(cString: sqlite3_errmsg($0)) } ?? "out of memory"
            sqlite3_close(h)
            throw Failure(description: "open \(path.lastPathComponent): \(msg)")
        }
        db = h
        // Wait for another connection's lock (a test's earlier store closing) for up to 5 s.
        sqlite3_busy_timeout(h, 5_000)
        try useWAL()
        try exec("PRAGMA synchronous = NORMAL")
        try exec("PRAGMA foreign_keys = ON")
    }

    deinit { sqlite3_close_v2(db) }

    /// The file keeps the mode, so only the first open ever changes it. Both stores open a new database at the same
    /// moment, and SQLite doesn't wait for this change (no busy timeout): the second one tries again for up to 5 s.
    private func useWAL() throws {
        for _ in 0..<500 {
            if (try? exec("PRAGMA journal_mode = WAL")) != nil { return }
            usleep(10_000)
        }
        try exec("PRAGMA journal_mode = WAL")
    }

    var userVersion: Int { (try? query("PRAGMA user_version") { $0.int(0) ?? 0 })?.first ?? 0 }

    func setUserVersion(_ v: Int) throws { try exec("PRAGMA user_version = \(v)") }

    /// Rows changed since the database was opened (tests).
    var totalChanges: Int { Int(sqlite3_total_changes(db)) }

    func exec(_ sql: String) throws {
        var err: UnsafeMutablePointer<CChar>?
        guard sqlite3_exec(db, sql, nil, nil, &err) == SQLITE_OK else {
            let msg = err.map { String(cString: $0) } ?? "error"
            sqlite3_free(err)
            throw Failure(description: msg)
        }
    }

    /// Runs `body` in one transaction: all of it is written, or none.
    func transaction<T>(_ body: () throws -> T) throws -> T {
        try exec("BEGIN IMMEDIATE")
        do {
            let v = try body()
            try exec("COMMIT")
            return v
        } catch {
            try? exec("ROLLBACK")
            throw error
        }
    }

    func prepare(_ sql: String) throws -> Statement {
        var s: OpaquePointer?
        guard sqlite3_prepare_v2(db, sql, -1, &s, nil) == SQLITE_OK, let s else {
            throw Failure(description: "\(String(cString: sqlite3_errmsg(db))) in \(sql)")
        }
        return Statement(s, db)
    }

    /// Runs a statement once with `values`.
    func run(_ sql: String, _ values: Value...) throws {
        let s = try prepare(sql)
        try s.run(values)
    }

    func query<T>(_ sql: String, _ values: Value..., row: (Statement) throws -> T) throws -> [T] {
        let s = try prepare(sql)
        try s.bind(values)
        var out: [T] = []
        while try s.step() { out.append(try row(s)) }
        return out
    }

    enum Value {
        case int(Int64), double(Double), text(String), blob(Data), null

        static func textOrNull(_ s: String?) -> Value { s.map { .text($0) } ?? .null }
        static func intOrNull(_ i: Int64?) -> Value { i.map { .int($0) } ?? .null }
        static func blobOrNull(_ d: Data?) -> Value { d.map { .blob($0) } ?? .null }
    }

    final class Statement {
        private let s: OpaquePointer
        private let db: OpaquePointer

        fileprivate init(_ s: OpaquePointer, _ db: OpaquePointer) { self.s = s; self.db = db }
        deinit { sqlite3_finalize(s) }

        /// SQLite copies text and blobs when they are bound.
        private static let transient = unsafeBitCast(-1, to: sqlite3_destructor_type.self)

        func bind(_ values: [Value]) throws {
            sqlite3_reset(s)
            sqlite3_clear_bindings(s)
            for (k, v) in values.enumerated() {
                let i = Int32(k + 1)
                let rc: Int32 = switch v {
                case .int(let n): sqlite3_bind_int64(s, i, n)
                case .double(let d): sqlite3_bind_double(s, i, d)
                case .text(let t): sqlite3_bind_text(s, i, t, -1, Self.transient)
                case .blob(let d): d.withUnsafeBytes { sqlite3_bind_blob(s, i, $0.baseAddress, Int32($0.count), Self.transient) }
                case .null: sqlite3_bind_null(s, i)
                }
                guard rc == SQLITE_OK else { throw Failure(description: String(cString: sqlite3_errmsg(db))) }
            }
        }

        /// Moves to the next row. False when there are no more.
        func step() throws -> Bool {
            switch sqlite3_step(s) {
            case SQLITE_ROW: return true
            case SQLITE_DONE: return false
            default: throw Failure(description: String(cString: sqlite3_errmsg(db)))
            }
        }

        /// Binds `values` and runs the statement to the end.
        func run(_ values: [Value]) throws {
            try bind(values)
            while try step() {}
        }

        func isNull(_ c: Int32) -> Bool { sqlite3_column_type(s, c) == SQLITE_NULL }
        func int(_ c: Int32) -> Int? { isNull(c) ? nil : Int(sqlite3_column_int64(s, c)) }
        func int64(_ c: Int32) -> Int64? { isNull(c) ? nil : sqlite3_column_int64(s, c) }
        func double(_ c: Int32) -> Double? { isNull(c) ? nil : sqlite3_column_double(s, c) }
        func text(_ c: Int32) -> String? { sqlite3_column_text(s, c).map { String(cString: $0) } }
        func blob(_ c: Int32) -> Data? {
            guard let p = sqlite3_column_blob(s, c) else { return isNull(c) ? nil : Data() }
            return Data(bytes: p, count: Int(sqlite3_column_bytes(s, c)))
        }
    }
}
