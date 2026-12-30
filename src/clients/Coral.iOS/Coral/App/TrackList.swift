import Foundation

/// What the Tracks page asks for: its sort ("title", "artist", `modified`, `bpm`, `key` or `alike`) and the trimmed text in Find in tracks.
struct TrackQuery: Hashable, Sendable {
    /// Recently modified, as the Tracks page saves it.
    static let modified = "modified"
    static let bpm = "bpm"
    static let key = "key"
    /// Most alike: only while the list starts from a track.
    static let alike = "alike"

    let sort: String
    let find: String
    /// The filter, as the server takes it: Camelot keys (none: any key), the BPM, and the id of the track to start from.
    let keys: [String]
    let from: Double?
    let to: Double?
    let seed: String?

    init(sort: String = "title", find: String = "", filter: MixFilter = MixFilter()) {
        self.sort = sort
        self.find = find.trimmingCharacters(in: .whitespacesAndNewlines)
        keys = filter.keys.map(\.camelot)
        from = filter.from
        to = filter.to
        seed = filter.seed?.id
    }

    var filtered: Bool { !keys.isEmpty || from != nil || to != nil || seed != nil }

    /// Only the server can answer it: the phone doesn't filter, or sort by BPM, key or sound. The downloaded tracks never
    /// stand in for its list.
    var needsServer: Bool { filtered || [Self.bpm, Self.key, Self.alike].contains(sort) }

    /// Title and Artist have letter headers.
    var hasLetters: Bool { ![Self.modified, Self.bpm, Self.key, Self.alike].contains(sort) }

    /// The server's name for the sort.
    var serverSort: Components.Schemas.TrackSort {
        switch sort {
        case "artist": .artist
        case Self.modified: .modified
        case Self.bpm: .bpm
        case Self.key: .key
        case Self.alike: .alike
        default: .title
        }
    }
}

/// A run of tracks under one letter on the Tracks page: `range` indexes `TrackList.tracks`. "#" can come twice:
/// numbers and symbols first, names in other scripts last. No letter: a sort that isn’t by name, one run with no heading.
struct TrackGroup: Equatable, Sendable, Identifiable {
    let letter: String?
    let range: Range<Int>
    var id: Int { range.lowerBound }
}

/// What the Tracks page draws: the server's list as far as it is loaded, or the downloaded tracks, in page order with
/// their letter groups. `body` only reads it (`docs/ios-code-rules.md`).
struct TrackList: Sendable {
    enum Source: Sendable { case server, downloaded }

    let query: TrackQuery
    let source: Source
    /// The server's Recently modified: the album dates it was asked with (`AlbumOrder.datesMark`).
    let datesMark: String?
    /// Every track the query has, loaded or not.
    private(set) var total: Int
    private(set) var tracks: [Track] = []
    private(set) var groups: [TrackGroup] = []
    /// How many of the server's rows have come: where the next page starts.
    private(set) var fetched = 0
    private var ids: Set<String> = []

    /// The server's first page.
    init(query: TrackQuery, page: [Track], total: Int, datesMark: String? = nil) {
        self.datesMark = datesMark
        self.query = query
        source = .server
        self.total = total
        append(page, total: total)
    }

    /// The downloaded tracks for `query`, sorted and searched on the phone in the server's order. `places` is that order
    /// for Recently modified (`ModifiedOrder`): a track without a place comes last.
    init(downloaded all: [Track], query: TrackQuery, places: [String: Int] = [:]) {
        datesMark = nil
        self.query = query
        source = .downloaded
        let found = all.filter { Self.matches($0, query.find) }
        let byArtist = query.sort == "artist"
        let modified = query.sort == TrackQuery.modified
        let sorted = found.map { (name: byArtist ? $0.artistLine : $0.title, place: modified ? places[$0.id] ?? .max : 0, track: $0) }.sorted { a, b in
            if a.place != b.place { return a.place < b.place }
            let c = a.name.localizedStandardCompare(b.name)
            return c == .orderedSame ? a.track.title.localizedStandardCompare(b.track.title) == .orderedAscending : c == .orderedAscending
        }
        total = sorted.count
        append(sorted.map(\.track), total: sorted.count)
    }

    var hasMore: Bool { source == .server && fetched < total }

    /// The server's next rows. A track that is listed already (the library changed between two pages) comes once.
    mutating func append(_ page: [Track], total: Int) {
        fetched += page.count
        // An empty page ends the list, whatever the total says.
        self.total = page.isEmpty ? min(total, fetched) : total
        for t in page where ids.insert(t.id).inserted {
            let letter = !query.hasLetters ? nil : Self.letter(query.sort == "artist" ? t.artistLine : t.title)
            if let last = groups.last, last.letter == letter {
                groups[groups.count - 1] = TrackGroup(letter: letter, range: last.range.lowerBound..<(tracks.count + 1))
            } else {
                groups.append(TrackGroup(letter: letter, range: tracks.count..<(tracks.count + 1)))
            }
            tracks.append(t)
        }
    }

    /// A row: the track and its place in the list.
    struct Row: Identifiable {
        let index: Int
        let track: Track
        var id: String { track.id }
    }

    /// The rows of one group, made as they are read.
    func rows(_ g: TrackGroup) -> LazyMapCollection<Range<Int>, Row> {
        g.range.lazy.map { [tracks] in Row(index: $0, track: tracks[$0]) }
    }

    private static func matches(_ t: Track, _ find: String) -> Bool {
        find.isEmpty || t.title.localizedStandardContains(find) || t.artistLine.localizedStandardContains(find)
            || t.album.name.localizedStandardContains(find)
    }

    /// A–Z, or # for anything else. Latin letters go where the server sorts them (Ø under O), so a letter comes once.
    static func letter(_ name: String) -> String {
        let l = ArtistGroups.letter(name)
        guard l == "#", let c = name.first, c.isLetter, let s = c.unicodeScalars.first, s.value < 0x250 || (0xFF21...0xFF5A).contains(s.value),
              let plain = String(c).applyingTransform(.init("Fullwidth-Halfwidth; Latin-ASCII"), reverse: false) else { return l }
        return ArtistGroups.letter(plain)
    }
}
