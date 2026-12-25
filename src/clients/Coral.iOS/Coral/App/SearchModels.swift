import SwiftUI

/// One chip's list, filled page by page.
struct SearchPage {
    var tracks: [Components.Schemas.TrackDto] = []
    var albums: [Album] = []
    var artists: [ArtistRef] = []
    var offset = 0
    var hasMore = true
    /// New for each query and chip. A load checks it after its request, so an answer for another list is dropped.
    let list = UUID()

    /// A load's answer for `list` at `offset` (nil: the request failed). An answer for an older list or offset (a
    /// query or chip that changed while it ran) leaves the page alone.
    mutating func take(_ res: Components.Schemas.SearchResultPaginatedCustomData?, list: UUID, offset: Int) {
        guard list == self.list, offset == self.offset else { return }
        guard let res else { hasMore = false; return }
        tracks += res.data.tracks
        albums += res.data.albums
        artists += res.data.artists
        self.offset = offset + 100
        hasMore = res.availableRecords > 0 && res.resultCount > 0
    }
}

/// The Top result card's item, as the server ranks it.
struct TopResult {
    enum Target { case artist(ArtistRef), album(Album), song(Track) }
    let target: Target

    static func pick(_ r: SearchResult) -> TopResult? {
        guard let t = r.topResult else { return nil }
        return switch t.kind {
        case .artist: t.artist.map { TopResult(target: .artist($0)) }
        case .album: t.album.map { TopResult(target: .album($0)) }
        case .track: t.track.map { TopResult(target: .song(Track($0))) }
        }
    }

    var id: String {
        switch target { case .artist(let a): a.id; case .album(let a): a.id; case .song(let t): t.id }
    }
    var title: String {
        switch target { case .artist(let a): a.name; case .album(let a): a.name; case .song(let t): t.title }
    }
    /// "Artist" alone: the API has no release count.
    var kind: String {
        switch target { case .artist: "Artist"; case .album(let a): "Album · \(a.artistLine)"; case .song(let t): "Track · \(t.artistLine)" }
    }
    var round: Bool { if case .artist = target { true } else { false } }
}

/// Recent searches: what was opened from search, newest first, ten at most.
struct RecentSearches {
    enum Kind: String, Codable { case artist, album, song }
    struct Item: Codable, Identifiable, Equatable {
        let kind: Kind
        let id: String
        let title: String
        let subtitle: String
        var albumId: String?
    }
    var items: [Item]

    private static let key = "recentSearches"

    static func load() -> RecentSearches {
        RecentSearches(items: (UserDefaults.standard.data(forKey: key).flatMap { try? JSONDecoder().decode([Item].self, from: $0) }) ?? [])
    }
    func save() {
        if let d = try? JSONEncoder().encode(items) { UserDefaults.standard.set(d, forKey: Self.key) }
    }
    /// Sign out: the next user doesn't see them.
    static func clear() { UserDefaults.standard.removeObject(forKey: key) }
    mutating func add(_ t: TopResult.Target) {
        let item: Item = switch t {
        case .artist(let a): Item(kind: .artist, id: a.id, title: a.name, subtitle: "Artist")
        case .album(let a): Item(kind: .album, id: a.id, title: a.name, subtitle: "Album · \(a.artistLine)", albumId: a.id)
        case .song(let s): Item(kind: .song, id: s.id, title: s.title, subtitle: "Track · \(s.artistLine)", albumId: s.album.id)
        }
        items.removeAll { $0.id == item.id }
        items.insert(item, at: 0)
        items = Array(items.prefix(10))
        save()
    }
}
