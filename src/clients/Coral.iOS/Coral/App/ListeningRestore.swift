import Foundation

/// Fills the listening history from the server's album lists, when the phone has none (after Sign out, or on a new
/// phone). It is close, not exact: the server has no list of the most played artists, so an artist's place comes from
/// their albums.
@MainActor
final class ListeningRestore {
    weak var app: AppModel?
    private var work: Task<Void, Never>?

    /// Runs after a library load (it reads the albums' artists), while the history is missing. A failed one runs again
    /// after the next load.
    func run() {
        guard work == nil, let app, app.account.historyMissing, let api = app.api else { return }
        work = Task {
            defer { if !Task.isCancelled { work = nil } }
            do {
                let recent = try await api.run { try await $0.recentlyPlayed(query: .init(limit: 100)).ok.body.json }
                let mostPlayed = try await api.run { try await $0.mostPlayedAlbums(query: .init(limit: 100)).ok.body.json }
                // Signed out while it loaded: this is the old account's.
                guard !Task.isCancelled else { return }
                app.listening.merge(Self.history(recent: recent, mostPlayed: mostPlayed, library: app.catalog.albumsById))
                app.catalog.historyChanged()
                _ = await app.store?.flush()
                guard !Task.isCancelled else { return }
                app.account.mark(historyMissing: false)
            } catch {
                Log.library.info("history not loaded: \(error.localizedDescription, privacy: .public)")
            }
        }
    }

    /// The session ended.
    func stop() {
        work?.cancel()
        work = nil
    }

    /// The most played album gets the most plays, the last one gets 1, and so does an album that was only played
    /// recently. `recent` is newest first; its playlists don't count.
    nonisolated static func history(recent: [RecentlyPlayed], mostPlayed: [Album], library: [String: Album]) -> History {
        var h = History()
        func add(_ id: String, _ plays: Int, _ artists: [ArtistRef]) {
            guard h.albums[id] == nil else { return }
            h.albums[id] = plays
            for a in artists where a.name != variousArtists { h.artists[a.id, default: 0] += plays }
        }
        for (i, a) in mostPlayed.enumerated() { add(a.id, mostPlayed.count - i, a.artists) }
        for r in recent where r.kind == .album {
            add(r.id, 1, library[r.id]?.artists ?? [])
            h.albumPlayed[r.id] = r.lastPlayedAt.timeIntervalSince1970
            h.lastAlbum = h.lastAlbum ?? r.id
        }
        return h
    }
}
