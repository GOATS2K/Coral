import Foundation

/// What the Tracks page asks for: its sort ("title" or "artist") and the trimmed text in Find in tracks.
struct TrackQuery: Hashable, Sendable {
    let sort: String
    let find: String

    init(sort: String = "title", find: String = "") {
        self.sort = sort
        self.find = find.trimmingCharacters(in: .whitespacesAndNewlines)
    }

    /// The server's name for the sort.
    var serverSort: Components.Schemas.TrackSort { sort == "artist" ? .artist : .title }
}

/// A run of tracks under one letter on the Tracks page: `range` indexes `TrackList.tracks`. "#" can come twice:
/// numbers and symbols first, names in other scripts last.
struct TrackGroup: Equatable, Sendable, Identifiable {
    let letter: String
    let range: Range<Int>
    var id: Int { range.lowerBound }
}

/// What the Tracks page draws: the server's list as far as it is loaded, or the downloaded tracks, in page order with
/// their letter groups. `body` only reads it (`docs/ios-code-rules.md`).
struct TrackList: Sendable {
    enum Source: Sendable { case server, downloaded }

    let query: TrackQuery
    let source: Source
    /// Every track the query has, loaded or not.
    private(set) var total: Int
    private(set) var tracks: [Track] = []
    private(set) var groups: [TrackGroup] = []
    /// How many of the server's rows have come: where the next page starts.
    private(set) var fetched = 0
    private var ids: Set<String> = []

    /// The server's first page.
    init(query: TrackQuery, page: [Track], total: Int) {
        self.query = query
        source = .server
        self.total = total
        append(page, total: total)
    }

    /// The downloaded tracks for `query`, sorted and searched on the phone in the server's order.
    init(downloaded all: [Track], query: TrackQuery) {
        self.query = query
        source = .downloaded
        let found = all.filter { Self.matches($0, query.find) }
        let byArtist = query.sort == "artist"
        let sorted = found.map { (name: byArtist ? $0.artistLine : $0.title, track: $0) }.sorted { a, b in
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
            let letter = Self.letter(query.sort == "artist" ? t.artistLine : t.title)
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
