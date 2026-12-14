import Foundation
import Observation

typealias PlaylistSummary = Components.Schemas.PlaylistSummaryDto
extension PlaylistSummary: Identifiable {}

/// The signed-in user's playlists (R19, R26), shared by the Playlists tab, playlist pages and Add to playlist.
/// Every change goes to the server, which answers with the updated playlist; the list is reloaded from it.
@MainActor @Observable
final class Playlists {
    private(set) var list: [PlaylistSummary]?
    /// Opened playlists, by id: the page and Add to playlist ("Already in it") read these.
    private(set) var details: [String: Playlist] = [:]
    private(set) var favourites: Components.Schemas.FavoritesSummaryDto?
    /// The last error, for the page to show.
    var error: String?
    /// R90: playlists whose last open didn't reach the server (in time). The page keeps what it has and shows
    /// "Couldn’t reach <server>." above it, or R17PageError with nothing to show.
    private(set) var openFailed: Set<String> = []
    @ObservationIgnored weak var app: AppModel?

    /// Finding 55: the list as last loaded, for offline (R82PlaylistsOffline).
    /// Task 105: opened playlists are saved too, so a page opens at once on a poor network and offline.
    private struct Saved: Codable {
        var list: [PlaylistSummary]
        var favourites: Components.Schemas.FavoritesSummaryDto?
        var details: [String: Playlist]?
    }
    private static var file: URL {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "Offline", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d.appending(path: "playlists.json")
    }

    init() {
        if let d = try? Data(contentsOf: Self.file), let s = try? JSONDecoder().decode(Saved.self, from: d) {
            list = s.list; favourites = s.favourites; details = s.details ?? [:]
        }
    }

    /// One serial queue for every write and the sign-out delete, so they land in the order they were made: an
    /// older snapshot never overwrites a newer one, and nothing is written back after `reset()`.
    private static let writer = DispatchQueue(label: "app.coral.playlists-save", qos: .utility)

    /// Writes the list and the opened playlists, off the main thread, in order.
    private func persist() {
        guard let list else { return }
        let saved = Saved(list: list, favourites: favourites, details: details), file = Self.file
        Self.writer.async {
            if let d = try? JSONEncoder().encode(saved) { try? d.write(to: file, options: .atomic) }
        }
    }

    /// What a playlist page shows before (or without) the server: the playlist as last opened, or one built from
    /// its download (R90PlaylistOffline).
    func local(_ id: String) -> Playlist? {
        details[id] ?? app.flatMap { Self.playlist(id, download: $0.downloads.item(.playlist, id), summary: list?.first { $0.id == id }) }
    }

    /// A playlist built from its download's entries, in the downloaded order. nil with no download (or no entries).
    nonisolated static func playlist(_ id: String, download: Downloads.Item?, summary: PlaylistSummary?) -> Playlist? {
        guard let item = download, !item.entries.isEmpty else { return nil }
        let entries = item.entries.enumerated().map { i, e in
            PlaylistTrack(id: "\(id):\(i)", position: Int32(i), addedAt: item.added, track: e.track)
        }
        let seconds = item.entries.reduce(0) { $0 + Int($1.track.durationInSeconds) }
        return Playlist(id: id, name: summary?.name ?? item.title, description: summary?.description ?? "",
                        trackCount: Int32(entries.count), durationInSeconds: Int32(seconds),
                        artworks: summary?.artworks ?? item.artwork.map { [$0] } ?? [],
                        createdAt: summary?.createdAt ?? item.added, updatedAt: summary?.updatedAt ?? item.added, tracks: entries)
    }

    func load() async {
        // Offline the saved list stands; it reloads when the server is back (AppModel.offline).
        guard let app, let api = app.api, !app.offline else { return }
        async let summary = try? api.run { try await $0.favoritesSummary().ok.body.json }
        do {
            list = try await api.run { try await $0.getPlaylists().ok.body.json }
            error = nil
        } catch { self.error = error.localizedDescription }
        favourites = await summary ?? favourites
        persist()
    }

    /// Asks the server for a playlist, for at most `firstLoadTimeout` (R90). Offline it doesn't ask: the page shows
    /// `local(id)`. A failure keeps what's saved and marks the playlist in `openFailed`.
    @discardableResult
    func open(_ id: String) async -> Playlist? {
        guard let app, let api = app.api, !app.offline else { return local(id) }
        do {
            let p = try await api.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.getPlaylist(path: .init(playlistId: id)).ok.body.json }
            details[id] = p
            openFailed.remove(id)
            persist()
            return p
        } catch {
            guard !Task.isCancelled else { return local(id) }
            self.error = error.localizedDescription
            openFailed.insert(id)
            if local(id) != nil { console("playlist \(id): \(error.localizedDescription), showing what's saved") }
            return local(id)
        }
    }

    /// New playlist (R19NewPlaylist), optionally starting with tracks.
    func create(name: String, tracks: [Track] = []) async -> Playlist? {
        await change(nil) { c in
            try await c.createPlaylist(body: .json(.init(name: name, trackIds: tracks.isEmpty ? nil : tracks.map(\.id)))).created.body.json
        }
    }

    func rename(_ id: String, to name: String) async {
        await change(id) { try await $0.updatePlaylist(path: .init(playlistId: id), body: .json(.init(name: name))).ok.body.json }
    }

    func delete(_ id: String) async {
        guard let api = app?.api else { return }
        list?.removeAll { $0.id == id }
        details[id] = nil
        do { _ = try await api.run { try await $0.deletePlaylist(path: .init(playlistId: id)).noContent } } catch { self.error = error.localizedDescription }
        await load()
    }

    func add(_ tracks: [Track], to id: String) async {
        _ = await change(id) { try await $0.addPlaylistTracks(path: .init(playlistId: id), body: .json(.init(trackIds: tracks.map(\.id)))).ok.body.json }
    }

    /// Undo of "Added to <playlist>": takes out the newest entry of that track.
    func undoAdd(_ a: PlaylistAdd) async {
        if details[a.playlistId] == nil { await open(a.playlistId) }
        guard let e = details[a.playlistId]?.tracks.filter({ $0.track.id == a.trackId }).max(by: { $0.position < $1.position }) else { return }
        await remove(e, from: a.playlistId)
    }

    func remove(_ entry: PlaylistTrack, from id: String) async {
        // Gone at once; the server's answer replaces it.
        details[id]?.tracks.removeAll { $0.id == entry.id }
        await change(id) { try await $0.removePlaylistTrack(path: .init(playlistId: id, playlistTrackId: entry.id)).ok.body.json }
    }

    /// Moves an entry to a 0-based position, as `List.onMove` reports it.
    func move(_ entry: PlaylistTrack, in id: String, to position: Int) async {
        if var p = details[id], let from = p.tracks.firstIndex(where: { $0.id == entry.id }) {
            let e = p.tracks.remove(at: from)
            p.tracks.insert(e, at: min(position, p.tracks.count))
            details[id] = p
        }
        await change(id) {
            try await $0.setPlaylistTrackPosition(path: .init(playlistId: id, playlistTrackId: entry.id), body: .json(.init(position: Int32(position)))).ok.body.json
        }
    }

    func recommendations(_ id: String) async -> [Track] {
        (try? await app?.api?.run { try await $0.recommendationsForPlaylist(path: .init(playlistId: id)).ok.body.json }) ?? []
    }

    /// Whether a playlist already holds a track (Add to playlist's "Already in it").
    func contains(_ id: String, _ track: Track) -> Bool {
        details[id]?.tracks.contains { $0.track.id == track.id } ?? false
    }

    private func change(_ id: String?, _ call: @escaping (Client) async throws -> Playlist) async -> Playlist? {
        guard let api = app?.api else { return nil }
        do {
            let p = try await api.run(call)
            details[p.id] = p
            openFailed.remove(p.id)
            error = nil
            await load()
            return p
        } catch {
            self.error = error.localizedDescription
            if let id { await open(id) }
            return nil
        }
    }

    func reset() {
        list = nil; details = [:]; openFailed = []; favourites = nil
        // After any write still queued, so the old account's playlists don't come back on disk.
        let file = Self.file
        Self.writer.async { try? FileManager.default.removeItem(at: file) }
    }
}

extension Playlist {
    /// Tracks in playlist order.
    var orderedTracks: [Track] { tracks.sorted { $0.position < $1.position }.map(\.track) }
}

/// R23PlayingNextAdded: a glass pill above the mini player after Play next, Add to queue or Add to playlist,
/// with Undo when the change can be taken back.
struct QueueNotice: Equatable, Identifiable {
    let id = UUID()
    var artwork: Artwork?
    var text: String
    /// The queue item Undo removes.
    var undo: UUID?
    /// Or the playlist a track was just added to (R59AddedToPlaylist): Undo removes it again.
    var undoPlaylist: PlaylistAdd?
    /// Or R91HiddenNotice: Undo hides the track again, or recommends it again.
    var undoRecommend: RecommendUndo? = nil
}

struct PlaylistAdd: Equatable {
    let playlistId: String
    let trackId: String
}

/// A short notice over the page (R24AlbumOfflineTap): an icon, a line and a smaller line. It goes after a few seconds.
struct Toast: Equatable, Identifiable {
    let id = UUID()
    var symbol: String
    var title: String
    var detail: String?
    /// Kept whole after the title, which alone is shortened to fit two lines (R24AlbumOfflineTap: " isn't downloaded").
    var suffix: String? = nil
}
