import Foundation
import Observation

/// What a group of albums shares. A label or genre goes by the server's id.
enum GroupKey: Hashable, Sendable {
    case label(String), genre(String), year(Int), compilations
}

/// The albums of one label, genre or year, or the compilations, newest release first.
struct AlbumGroup: Identifiable, Sendable {
    let key: GroupKey
    let name: String
    fileprivate(set) var albums: [Album] = []
    /// Labels only: the albums under their years, newest and oldest first.
    fileprivate(set) var newest: [YearSection] = []
    fileprivate(set) var oldest: [YearSection] = []
    var id: GroupKey { key }
    /// Four covers for a mosaic: albums with art, newest first.
    var artworks: [Artwork] { Array(albums.lazy.compactMap(\.artworks).prefix(4)) }
    var countText: String { plural(albums.count, "album") }
}

/// A label's albums of one year. Nil: they have no usable year.
struct YearSection: Identifiable, Sendable {
    let year: Int?
    fileprivate(set) var albums: [Album]
    var id: Int { year ?? 0 }
    var title: String { year.map(String.init) ?? "No year" }
}

struct Decade: Identifiable, Sendable {
    let id: Int
    fileprivate(set) var years: [AlbumGroup]
}

/// The labels, genres, years and compilations of the album list, built off the main thread once per change to it.
@MainActor @Observable
final class LibraryFacets {
    struct Lists: Sendable {
        fileprivate(set) var groups: [GroupKey: AlbumGroup] = [:]
        /// The biggest first, and by name.
        var labels: [AlbumGroup] = []
        var labelsByName: [AlbumGroup] = []
        /// The first label under each letter, by name.
        var firstLabel: [String: GroupKey] = [:]
        var genres: [AlbumGroup] = []
        var decades: [Decade] = []
        /// The albums' tracks. Nil with an album saved by an older version, which has no count.
        var trackCount: Int?
        /// Three covers each for the Albums and Tracks tiles.
        var albumArt: [Artwork] = []
        var trackArt: [Artwork] = []
        /// The server sends genres, so it can also play a group (2.4 and newer).
        var canPlay = false

        /// A group by its key, or by its name: a label or genre gets a new id when its oldest spelling goes.
        func group(_ key: GroupKey, name: String) -> AlbumGroup? {
            if let g = groups[key] { return g }
            return switch key {
            case .label: labels.first { $0.name == name }
            case .genre: genres.first { $0.name == name }
            default: nil
            }
        }
    }

    private(set) var lists = Lists()
    /// The build running for the latest album list.
    @ObservationIgnored private(set) var building: Task<Void, Never>?
    /// The groups with music on the phone, for the downloaded albums they were made from.
    @ObservationIgnored private var phone: (albums: Set<String>, keys: Set<GroupKey>, shelf: [AlbumGroup])?

    func update(albums: [Album]) {
        building?.cancel()
        building = Task {
            let new = await Task.detached(priority: .userInitiated) { Self.build(albums) }.value
            guard !Task.isCancelled else { return }
            phone = nil
            lists = new
        }
    }

    /// The groups with an album in `albums` (the downloaded ones).
    func onPhone(_ albums: Set<String>) -> Set<GroupKey> { made(albums).keys }

    /// The overview's 20 labels, the biggest first. With `downloaded` (offline), those with music on the phone lead.
    func shelf(downloaded albums: Set<String>?) -> [AlbumGroup] {
        guard let albums else { return Array(lists.labels.prefix(20)) }
        return made(albums).shelf
    }

    private func made(_ albums: Set<String>) -> (albums: Set<String>, keys: Set<GroupKey>, shelf: [AlbumGroup]) {
        let lists = self.lists
        if let phone, phone.albums == albums { return phone }
        let keys = Set(lists.groups.values.lazy.filter { $0.albums.contains { albums.contains($0.id) } }.map(\.key))
        let (here, away) = (lists.labels.filter { keys.contains($0.key) }, lists.labels.filter { !keys.contains($0.key) })
        let new = (albums, keys, Array((here + away).prefix(20)))
        phone = new
        return new
    }

    nonisolated static func build(_ albums: [Album], thisYear: Int = Calendar(identifier: .gregorian).component(.year, from: .now)) -> Lists {
        var l = Lists()
        // Sorted once: every group then fills in this order.
        for (year, a) in sorted(albums, newest: true, thisYear: thisYear) {
            func add(_ key: GroupKey, _ name: String) { l.groups[key, default: AlbumGroup(key: key, name: name)].albums.append(a) }
            if let label = a.label {
                add(.label(label.id), label.name)
                append(a, year, to: &l.groups[.label(label.id)]!.newest)
            }
            for g in a.genres ?? [] { add(.genre(g.id), g.name) }
            if let year { add(.year(year), String(year)) }
            if a.type == .compilation { add(.compilations, "Compilations") }
        }
        for (year, a) in sorted(albums, newest: false, thisYear: thisYear) {
            if let label = a.label { append(a, year, to: &l.groups[.label(label.id)]!.oldest) }
        }
        let byName = l.groups.values.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        var years: [AlbumGroup] = []
        for g in byName {
            switch g.key {
            case .label:
                l.labelsByName.append(g)
                let letter = ArtistGroups.letter(g.name)
                if l.firstLabel[letter] == nil { l.firstLabel[letter] = g.key }
            case .genre: l.genres.append(g)
            case .year: years.append(g)
            case .compilations: break
            }
        }
        // The sort keeps the names' order between two of one size.
        l.labels = l.labelsByName.sorted { $0.albums.count > $1.albums.count }
        l.genres.sort { $0.albums.count > $1.albums.count }
        for y in years.reversed() {
            guard case .year(let n) = y.key else { continue }
            if l.decades.last?.id == n / 10 * 10 { l.decades[l.decades.count - 1].years.append(y) } else { l.decades.append(Decade(id: n / 10 * 10, years: [y])) }
        }
        let counts = albums.compactMap(\.trackCount)
        if counts.count == albums.count { l.trackCount = Int(counts.reduce(0, +)) }
        let art = Array(albums.lazy.compactMap(\.artworks).prefix(6))
        l.albumArt = Array(art.prefix(3))
        l.trackArt = Array(art.dropFirst(3))
        l.canPlay = albums.contains { $0.genres != nil }
        return l
    }

    private nonisolated static func append(_ a: Album, _ year: Int?, to sections: inout [YearSection]) {
        if let last = sections.last, last.year == year { sections[sections.count - 1].albums.append(a) } else { sections.append(YearSection(year: year, albums: [a])) }
    }

    /// The server's order for playing a group (`TrackGroupService.InOrder`), with each album's year: by year, then full
    /// dates before months and years alone, by date, name and id. Albums without a year come last both ways.
    private nonisolated static func sorted(_ albums: [Album], newest: Bool, thisYear: Int) -> [(year: Int?, album: Album)] {
        let rows = albums.map { (year: $0.listedYear(thisYear), date: $0.releaseDate ?? "", name: $0.name.uppercased(), album: $0) }
        return rows.sorted { a, b in
            if a.year != b.year {
                guard let x = a.year, let y = b.year else { return a.year != nil }
                return (x > y) == newest
            }
            if a.date.utf8.count != b.date.utf8.count { return a.date.utf8.count > b.date.utf8.count }
            if a.date != b.date { return (a.date > b.date) == newest }
            return (a.name, a.album.id) < (b.name, b.album.id)
        }.map { ($0.year, $0.album) }
    }
}

extension Album {
    /// The year an album is listed under, as the server works it out (`ReleaseYears.Of`): the date's, else releaseYear.
    /// 0 and a year after next year are no year.
    func listedYear(_ thisYear: Int) -> Int? {
        let year = releaseDate.flatMap { $0.count >= 4 ? Int($0.prefix(4)) : nil } ?? Int(releaseYear)
        return year > 0 && year <= thisYear + 1 ? year : nil
    }
}
