import Foundation
import Observation

/// The albums of one label, genre or year, newest release first.
struct AlbumGroup: Identifiable, Hashable, Sendable {
    let name: String
    let albums: [Album]
    /// Four covers for a mosaic: albums with art, newest first.
    let artworks: [Artwork]
    var id: String { name }
    var countText: String { plural(albums.count, "album") }
}

/// The albums of a label or genre under one year header.
struct YearGroup: Identifiable, Hashable, Sendable {
    let year: Int
    let albums: [Album]
    var id: Int { year }
    var title: String { year > 0 ? String(year) : "No year" }
}

/// What the Library tab shows beyond the album and artist lists: labels, genres, years and compilations, built once
/// per change to the album list, off the main thread.
///
/// Design branch: the server's album list has no label, catalogue number or genre yet. A debug build reads them from
/// Documents/design-facets.json ({ albumId: { label, catalog, genres } }); without the file there are no labels or
/// genres.
@MainActor @Observable
final class LibraryFacets {
    struct Lists: Sendable {
        var labels: [AlbumGroup] = []
        var labelsByName: [AlbumGroup] = []
        var genres: [AlbumGroup] = []
        var years: [AlbumGroup] = []
        var compilations: [Album] = []
        var catalog: [String: String] = [:]
        /// Three covers for each tile, different ones for each.
        var albumArt: [Artwork] = []
        var trackArt: [Artwork] = []
    }

    struct Extra: Codable, Sendable {
        var label: String?
        var catalog: String?
        var genres: [String]?
    }

    private(set) var lists = Lists()
    /// The tracks of 30 minutes or more, longest first (nil until the track list loaded), without the removed ones.
    private(set) var mixes: [Track]?
    /// Every track of 30 minutes or more.
    @ObservationIgnored private var long: [Track]?
    /// The tracks the user took off Mixes. (Design branch: kept on this phone; the server will keep it.)
    private(set) var notMixes = Set(UserDefaults.standard.stringArray(forKey: "designNotMixes") ?? [])
    var notice: MixNotice?
    @ObservationIgnored private var built: [Album]?

    nonisolated static let mixSeconds = 30 * 60

    func update(albums: [Album]) async {
        guard built != albums else { return }
        let l = await Task.detached(priority: .userInitiated) { Self.build(albums, extra: Self.extra()) }.value
        guard !Task.isCancelled else { return }
        built = albums
        lists = l
    }

    func update(tracks: [Track]?) async {
        guard let tracks else { return }
        long = await Task.detached(priority: .userInitiated) {
            tracks.filter { Int($0.durationInSeconds) >= Self.mixSeconds }.sorted { $0.durationInSeconds > $1.durationInSeconds }
        }.value
        showMixes()
    }

    /// Takes `track` off the list, and offers the other mixes of its album.
    func removeFromMixes(_ track: Track) {
        let more = (mixes ?? []).filter { $0.album.id == track.album.id && $0.id != track.id }.map(\.id)
        set(notMixes.union([track.id]))
        notice = MixNotice(removed: [track.id], more: more)
    }

    func removeMore(_ n: MixNotice) {
        set(notMixes.union(n.more))
        notice = MixNotice(removed: n.removed + n.more)
    }

    func undo(_ n: MixNotice) {
        set(notMixes.subtracting(n.removed))
        notice = nil
    }

    func addToMixes(_ track: Track) { set(notMixes.subtracting([track.id])) }

    private func set(_ ids: Set<String>) {
        notMixes = ids
        UserDefaults.standard.set(Array(ids), forKey: "designNotMixes")
        showMixes()
    }

    private func showMixes() { mixes = long.map { l in l.filter { !notMixes.contains($0.id) } } }

    func label(_ name: String) -> AlbumGroup? { lists.labels.first { $0.name == name } }
    func genre(_ name: String) -> AlbumGroup? { lists.genres.first { $0.name == name } }
    func year(_ name: String) -> AlbumGroup? { lists.years.first { $0.name == name } }

    nonisolated static func extra() -> [String: Extra] {
        #if DEBUG
        let url = URL.documentsDirectory.appending(path: "design-facets.json")
        guard let d = try? Data(contentsOf: url) else { return [:] }
        return (try? JSONDecoder().decode([String: Extra].self, from: d)) ?? [:]
        #else
        return [:]
        #endif
    }

    nonisolated static func build(_ albums: [Album], extra: [String: Extra]) -> Lists {
        var l = Lists()
        var labels: [String: [Album]] = [:], genres: [String: [Album]] = [:], years: [Int: [Album]] = [:]
        for a in albums {
            if a.isCompilation { l.compilations.append(a) }
            if a.releaseYear > 0 { years[Int(a.releaseYear), default: []].append(a) }
            guard let e = extra[a.id.lowercased()] else { continue }
            if let n = e.label { labels[n, default: []].append(a) }
            for g in Set(e.genres ?? []) { genres[g, default: []].append(a) }
            if let c = e.catalog, !c.isEmpty { l.catalog[a.id] = c }
        }
        let bySize = { (a: AlbumGroup, b: AlbumGroup) in
            a.albums.count == b.albums.count ? a.name.localizedStandardCompare(b.name) == .orderedAscending : a.albums.count > b.albums.count
        }
        l.labels = labels.map { group($0.key, $0.value) }.sorted(by: bySize)
        l.labelsByName = l.labels.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        l.genres = genres.map { group($0.key, $0.value) }.sorted(by: bySize)
        l.years = years.keys.sorted(by: >).map { group(String($0), years[$0]!) }
        l.compilations = ReleaseGroup.newest(l.compilations)
        let art = albums.filter { !$0.isCompilation }.compactMap(\.artworks)
        l.albumArt = Array(art.prefix(3))
        l.trackArt = Array(art.dropFirst(3).prefix(3))
        return l
    }

    private nonisolated static func group(_ name: String, _ albums: [Album]) -> AlbumGroup {
        let sorted = ReleaseGroup.newest(albums)
        return AlbumGroup(name: name, albums: sorted, artworks: Array(sorted.compactMap(\.artworks).prefix(4)))
    }

    /// Newest or oldest year first; albums keep their order inside a year.
    nonisolated static func byYear(_ albums: [Album], oldestFirst: Bool) -> [YearGroup] {
        let g = Dictionary(grouping: albums) { Int($0.releaseYear) }
        return g.keys.sorted { oldestFirst ? $0 < $1 : $0 > $1 }.map { YearGroup(year: $0, albums: g[$0]!) }
    }
}
