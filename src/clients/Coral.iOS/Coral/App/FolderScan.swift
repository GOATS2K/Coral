import Foundation

typealias MusicFolder = Components.Schemas.MusicFolderDto

/// Where a music folder's scan is, for its row in Settings › Music folders. The same states and words as Coral.Web's
/// `folderStatus` (src/lib/folders.ts) and Desktop.
enum FolderScanState: Equatable, Sendable {
    /// No scan: the row shows when the folder was last checked.
    case idle
    /// Queued behind another scan, or held for the GPU question.
    case waiting
    /// The server lists the folder's files.
    case listing(filesFound: Int)
    /// The server reads the tracks.
    case reading(done: Int, total: Int)

    /// `scan` is the counted scan; `pendingScan` (newer servers) one that waits or lists. An older server sends only
    /// `scan`, with no phase, and only once counted: that reads as `reading`, as before.
    init(_ folder: MusicFolder) {
        let shown = (folder.scan ?? folder.pendingScan).flatMap { $0.completedAt == nil && !$0.isFailed ? $0 : nil }
        self = shown.map(Self.init) ?? (folder.scanHeld == true ? .waiting : .idle)
    }

    /// The scan to show of all that are going on: one that reads, else one that lists, else one that waits. A scan
    /// that only analyses is over here: its tracks are in the library.
    init(_ scans: [Components.Schemas.ScanJobProgress], held: Bool) {
        let going = scans.filter { $0.completedAt == nil && !$0.isFailed && $0.phase != .analysing }
        let shown = going.first { $0.phase == .reading || $0.phase == nil } ?? going.first { $0.phase == .listing } ?? going.first
        self = shown.map(Self.init) ?? (held ? .waiting : .idle)
    }

    private init(_ s: Components.Schemas.ScanJobProgress) {
        switch s.phase {
        case .waiting: self = .waiting
        case .listing: self = .listing(filesFound: Int(s.filesFound ?? 0))
        case .reading, .analysing, nil:
            let done = Int(s.tracksAdded + s.tracksUpdated)
            self = .reading(done: done, total: max(Int(s.expectedTracks), done))
        }
    }

    /// A scan is queued, held or running: the page polls every 2 s.
    var busy: Bool { self != .idle }

    /// A scan is queued or running (not held): "Scan all folders now" is dimmed.
    static func scanning(_ folder: MusicFolder) -> Bool {
        (folder.scan ?? folder.pendingScan).map { $0.completedAt == nil && !$0.isFailed } ?? false
    }

    /// The bar's fill: nil when no scan shows (no bar), 0 until there is a total.
    var fraction: Double? {
        switch self {
        case .idle: nil
        case .waiting, .listing: 0
        case .reading(let done, let total): total > 0 ? Double(done) / Double(total) : 0
        }
    }

    /// The row's line while a scan shows; nil when idle.
    func text(locale: Locale = .current) -> String? {
        let n = { (v: Int) in v.formatted(.number.locale(locale)) }
        switch self {
        case .idle: return nil
        case .waiting: return "Waiting to scan"
        case .listing(let found): return found > 0 ? "Scanning · \(n(found)) files found" : "Scanning"
        // No total yet (a rescan that finds nothing new): "Scanning", as on Coral.Web.
        case .reading(let done, let total): return total > 0 ? "Scanning · \(n(done)) of \(n(total))" : "Scanning"
        }
    }
}
