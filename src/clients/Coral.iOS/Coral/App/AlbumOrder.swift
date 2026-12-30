import Foundation
import Observation

enum AlbumSort: String, CaseIterable {
    case added, modified, title, artist, year, played
    var label: String {
        switch self {
        case .added: "Recently added"
        case .modified: "Recently modified"
        case .title: "Title"
        case .artist: "Artist"
        case .year: "Year"
        case .played: "Recently played"
        }
    }
}

/// The album list in each of the Albums tab's sorts, and Downloaded only, built once per change. Views read it:
/// `body` does no sorting or filtering (`docs/ios-code-rules.md`).
/// A play makes its album the most recently played and leaves every other album where it was, so Recently played
/// moves that album to the front (one pass) and never sorts again.
@MainActor @Observable
final class AlbumOrder {
    /// Every album, newest added first (`AppModel.albums`).
    private(set) var all: [Album] = []
    /// Changes when an album's modified date does. Nil when no album has one: a server without Recently modified.
    private(set) var datesMark: String?
    /// The server doesn't have Recently modified. False until there are albums.
    var noDates: Bool { !all.isEmpty && datesMark == nil }
    /// The sorts the menu offers.
    var sorts: [AlbumSort] { AlbumSort.allCases.filter { $0 != .modified || datesMark != nil } }
    /// What a saved choice shows: the default when the server doesn't have it.
    func usable(_ sort: AlbumSort) -> AlbumSort { sort == .modified && noDates ? .added : sort }
    /// The same for the Tracks page's sort.
    func usable(tracks sort: String) -> String { sort == TrackQuery.modified && noDates ? "title" : sort }
    /// Bumped when the Recently played order changes, so views showing it redraw.
    private(set) var playedChanges = 0
    /// When each album was last played on this phone (seconds since 1970), from the listening history.
    @ObservationIgnored private var playedAt: [String: Double] = [:]
    /// Every album in each sort that was asked for.
    @ObservationIgnored private var sorted: [AlbumSort: [Album]] = [:]
    /// Downloaded only, by sort, for the downloaded set it was made from.
    @ObservationIgnored private var downloaded: [AlbumSort: (ids: Set<String>, albums: [Album])] = [:]
    #if DEBUG
    /// How many times a list was sorted or filtered (tests).
    @ObservationIgnored private(set) var builds = 0
    #endif

    func update(albums: [Album], played: [String: Double]) {
        playedAt = played
        sorted = [:]
        downloaded = [:]
        all = albums
        let mark = Self.mark(albums)
        if datesMark != mark { datesMark = mark }
    }

    private static func mark(_ albums: [Album]) -> String? {
        let dates = albums.compactMap { $0.modifiedAt.map { Int($0.timeIntervalSince1970) } }
        return dates.isEmpty ? nil : "\(albums.count) \(dates.reduce(0, +))"
    }

    /// The albums in `sort`; with `downloaded`, only the albums in it. A read with the same inputs is a lookup and
    /// one set compare.
    func albums(_ sort: AlbumSort, downloaded ids: Set<String>? = nil) -> [Album] {
        // Read on every call, so a view that asks follows the albums, and Recently played follows plays.
        let all = self.all
        if sort == .played { _ = playedChanges }
        let full: [Album]
        if let s = sorted[sort] { full = s } else {
            full = Self.sort(all, by: sort, played: playedAt)
            sorted[sort] = full
            count()
        }
        guard let ids else { return full }
        if let d = downloaded[sort], d.ids == ids { return d.albums }
        let kept = full.filter { ids.contains($0.id) }
        downloaded[sort] = (ids, kept)
        count()
        return kept
    }

    /// A track of `albumId` started at `time`: the album is now the most recently played.
    func played(_ albumId: String, at time: Double) {
        playedAt[albumId] = time
        guard var order = sorted[.played] else { return }
        guard order.first?.id != albumId, let i = order.firstIndex(where: { $0.id == albumId }) else { return }
        order.insert(order.remove(at: i), at: 0)
        sorted[.played] = order
        downloaded[.played] = nil
        playedChanges += 1
    }

    private func count() {
        #if DEBUG
        builds += 1
        #endif
    }

    /// The Albums tab's sorts. `all` is newest added first; albums never played keep that order after the played ones.
    nonisolated static func sort(_ all: [Album], by sort: AlbumSort, played: [String: Double]) -> [Album] {
        let byName = { (a: Album, b: Album) in a.name.localizedCaseInsensitiveCompare(b.name) == .orderedAscending }
        switch sort {
        case .added: return all
        case .modified:
            // As the web app: to the second, and the added date for an album without one.
            let at = all.map { ($0.modifiedAt ?? $0.createdAt).timeIntervalSince1970.rounded(.down) }
            return all.indices.sorted { a, b in
                at[a] == at[b] ? all[a].name.localizedStandardCompare(all[b].name) == .orderedAscending : at[a] > at[b]
            }.map { all[$0] }
        case .title: return all.sorted(by: byName)
        case .artist:
            let lines = all.map(\.artistLine), release = ReleaseOrder(all)
            return all.indices.sorted { a, b in
                let c = lines[a].localizedCaseInsensitiveCompare(lines[b])
                return c == .orderedSame ? release.before(a, b) ?? false : c == .orderedAscending
            }.map { all[$0] }
        case .year: return ReleaseOrder.sort(all, then: byName)
        case .played:
            return all.enumerated().sorted { a, b in
                let x = played[a.element.id] ?? 0, y = played[b.element.id] ?? 0
                return x == y ? a.offset < b.offset : x > y
            }.map(\.element)
        }
    }
}
