import Foundation

/// Brings the account's listening history back from the server, when the phone has none (after Sign out, or on a new
/// phone). The server has no list of the most played artists, so the history is built from the albums played and the
/// tracks played most by their artists.
@MainActor
final class ListeningRestore {
    weak var app: AppModel?
    private var work: Task<Void, Never>?

    /// How many artists are asked for their tracks, and how many at a time.
    nonisolated static let maxArtists = 30, atOnce = 4

    /// Runs after a library load (it reads the albums' artists), once per session, while the history is missing. A failed
    /// one runs again after the next load.
    func run() {
        guard work == nil, let app, app.account.historyMissing, let api = app.api else { return }
        let albums = app.catalog.albumsById
        work = Task {
            defer { if !Task.isCancelled { work = nil } }
            do {
                let history = try await Self.fetch(api, albums: albums)
                // Signed out while it loaded: this is the old account's.
                guard !Task.isCancelled, app.api === api else { return }
                await app.takeHistory(history)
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

    // MARK: The server's answers

    /// What the server knows of the account's plays.
    struct Answers: Sendable {
        /// Newest first.
        var recent: [RecentlyPlayed] = []
        /// Most played first.
        var mostPlayed: [Album] = []
        var tracks: [Components.Schemas.PlayedTrackDto] = []

        /// The albums in `recent`, with what the library knows of them.
        func recentAlbums(_ albums: [String: Album]) -> [Album] { recent.filter { $0.kind == .album }.compactMap { albums[$0.id] } }
    }

    nonisolated static func fetch(_ api: CoralAPI, albums: [String: Album]) async throws -> History {
        var a = Answers()
        a.recent = try await api.run { try await $0.recentlyPlayed(query: .init(limit: 100)).ok.body.json }
        a.mostPlayed = try await api.run { try await $0.mostPlayedAlbums(query: .init(limit: 100)).ok.body.json }
        let ids = artists(a, albums: albums)
        a.tracks = try await withThrowingTaskGroup(of: [Components.Schemas.PlayedTrackDto].self) { group in
            var all: [Components.Schemas.PlayedTrackDto] = [], waiting = ids[...]
            func next() {
                guard let id = waiting.popFirst() else { return }
                group.addTask {
                    do {
                        return try await api.run { try await $0.mostPlayedArtistTracks(path: .init(artistId: id), query: .init(limit: 50)).ok.body.json.data }
                    } catch APIError.notFound {
                        // The artist left the library since the album list loaded.
                        return []
                    }
                }
            }
            for _ in 0..<atOnce { next() }
            while let tracks = try await group.next() {
                all += tracks
                next()
            }
            return all
        }
        return history(a, albums: albums)
    }

    /// The artists to ask for their tracks: those of the most played albums, then of the recent ones.
    nonisolated static func artists(_ a: Answers, albums: [String: Album]) -> [String] {
        var seen = Set<String>()
        return Array((a.mostPlayed + a.recentAlbums(albums)).flatMap(\.artists)
            .filter { $0.name != variousArtists && seen.insert($0.id).inserted }.map(\.id).prefix(maxArtists))
    }

    /// The history as this phone would have counted it. An album with no counted plays (a track was only started) counts
    /// as one play for itself and its artists.
    nonisolated static func history(_ a: Answers, albums: [String: Album]) -> History {
        var h = History(), seen = Set<String>()
        for p in a.tracks where seen.insert(p.track.id).inserted {
            let n = Int(p.playCount), album = p.track.album.id
            h.songs[p.track.id] = n
            h.songInfo[p.track.id] = Track(p.track)
            h.albums[album, default: 0] += n
            for artist in p.track.artists { h.artists[artist.id, default: 0] += n }
            h.albumPlayed[album] = max(h.albumPlayed[album] ?? 0, p.lastPlayedAt.timeIntervalSince1970)
        }
        for album in a.mostPlayed + a.recentAlbums(albums) where h.albums[album.id] == nil {
            h.albums[album.id] = 1
            for artist in album.artists where artist.name != variousArtists { h.artists[artist.id, default: 0] += 1 }
        }
        for r in a.recent where r.kind == .album {
            h.albums[r.id] = h.albums[r.id] ?? 1
            h.albumPlayed[r.id] = max(h.albumPlayed[r.id] ?? 0, r.lastPlayedAt.timeIntervalSince1970)
        }
        h.lastAlbum = h.albumPlayed.max { $0.value < $1.value }?.key
        return h
    }
}
