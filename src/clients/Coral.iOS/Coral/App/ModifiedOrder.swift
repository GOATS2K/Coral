import Foundation

/// The server's Recently modified order of the downloaded tracks, kept on the phone for Tracks offline: a track has no
/// date of its own in the API. It is asked for in the background, when an album's date changed or a download has a
/// track with no place yet.
@MainActor
final class ModifiedOrder {
    /// The place of each downloaded track in the server's list. The ones the server doesn't have come last.
    private(set) var places: [String: Int] = [:]
    /// The album dates the places were made with (`AlbumOrder.datesMark`).
    private var mark: String?
    weak var app: AppModel?
    private let store: LibraryStore?
    private var loading = false
    /// Asked for while a load was running: it runs once more.
    private var again = false

    init(store: LibraryStore?) { self.store = store }

    /// The launch's saved places.
    func apply(saved: [String: Int], mark: String?) { places = saved; self.mark = mark }

    func refresh() async {
        guard !loading else { again = true; return }
        loading = true
        defer { loading = false }
        repeat { again = false; await load() } while again
    }

    private func load() async {
        guard let app, let api = app.api, let mark = app.catalog.albumOrder.datesMark else { return }
        await app.downloads.ready()
        let wanted = Set(app.downloads.items.flatMap(\.entries).map(\.track.id))
        guard !wanted.isEmpty, mark != self.mark || !wanted.allSatisfy({ places[$0] != nil }) else { return }
        do {
            let ids = try await api.run { try await $0.trackIds(query: .init(sort: .modified, count: 100_000)).ok.body.json }
            let new = await Task.detached(priority: .utility) { Self.places(of: wanted, in: ids) }.value
            guard app.api === api else { return }
            let changed = new.filter { places[$0.key] != $0.value }, removed = places.keys.filter { new[$0] == nil }
            places = new
            self.mark = mark
            store?.send(.modifiedOrder(changed, removed: Array(removed), mark: mark))
            await app.library.downloadsChanged()
        } catch {
            Log.library.error("modified order failed: \(error.localizedDescription, privacy: .public)")
        }
    }

    nonisolated private static func places(of wanted: Set<String>, in ids: [String]) -> [String: Int] {
        var places = Dictionary(wanted.map { ($0, ids.count) }, uniquingKeysWith: { a, _ in a })
        for (i, id) in ids.enumerated() where wanted.contains(id) { places[id] = i }
        return places
    }

    /// Sign out. The store's rows go with the library's (`clearLibrary`).
    func reset() { places = [:]; mark = nil }

    #if DEBUG
    /// Previews and shot cases: a fixed order, no server.
    func design(places: [String: Int]) { self.places = places }
    #endif
}
