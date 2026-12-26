import Foundation
import Observation

/// The Artists tab's letter headers and the artists under each, in the list's A to Z order.
struct ArtistGroups: Equatable {
    /// A–Z, then #, only letters with artists.
    let letters: [String]
    let groups: [String: [LibraryArtist]]

    static let empty = ArtistGroups(letters: [], groups: [:])
    /// Every letter the A–Z index can show, in order.
    static let rail = Array("ABCDEFGHIJKLMNOPQRSTUVWXYZ").map(String.init) + ["#"]

    var isEmpty: Bool { letters.isEmpty }
    var count: Int { groups.values.reduce(0) { $0 + $1.count } }

    /// A–Z, then # for names that don't start with a letter.
    nonisolated static func letter(_ name: String) -> String {
        let first = name.folding(options: [.diacriticInsensitive, .caseInsensitive], locale: nil).first.map { String($0).uppercased() } ?? "#"
        return ("A"..."Z").contains(first) && first.count == 1 ? first : "#"
    }

    /// Groups `artists` (kept in their order) under their letters. Folds each name once.
    static func build(_ artists: [LibraryArtist]) -> ArtistGroups {
        let groups = Dictionary(grouping: artists) { letter($0.name) }
        return ArtistGroups(letters: rail.filter { groups[$0] != nil }, groups: groups)
    }

    /// Only the artists in `ids`; letters left with none drop out. No folding: the groups are already made.
    func keeping(_ ids: Set<String>) -> ArtistGroups {
        var kept: [String: [LibraryArtist]] = [:]
        for l in letters {
            let g = groups[l, default: []].filter { ids.contains($0.id) }
            if !g.isEmpty { kept[l] = g }
        }
        return ArtistGroups(letters: letters.filter { kept[$0] != nil }, groups: kept)
    }
}

/// The artist list grouped by letter, built once per change to the list. Views read it: `body` does no grouping,
/// filtering or name folding (`docs/ios-code-rules.md`). Z to A reads the same groups reversed.
@MainActor @Observable
final class ArtistIndex {
    /// Every artist.
    private(set) var all = ArtistGroups.empty
    /// Every artist by id (an artist's picture, an artist page's releases): a lookup, no search.
    private(set) var byId: [String: LibraryArtist] = [:]
    /// The groups for the last downloaded set asked for (Downloaded only). Built on the first ask for a set, so a
    /// redraw with the same set is one compare.
    @ObservationIgnored private var downloadedCache: (ids: Set<String>, groups: ArtistGroups)?
    #if DEBUG
    /// How many times groups were built (tests).
    @ObservationIgnored private(set) var builds = 0
    #endif

    func update(artists: [LibraryArtist]) {
        let next = ArtistGroups.build(artists)
        #if DEBUG
        builds += 1
        #endif
        downloadedCache = nil
        all = next
        byId = Dictionary(artists.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
    }

    /// The artists with something on the phone (`ids`), grouped.
    func downloaded(_ ids: Set<String>) -> ArtistGroups {
        if let c = downloadedCache, c.ids == ids { return c.groups }
        let g = all.keeping(ids)
        #if DEBUG
        builds += 1
        #endif
        downloadedCache = (ids, g)
        return g
    }
}
