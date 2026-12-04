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
    @ObservationIgnored weak var app: AppModel?

    /// Finding 55: the list as last loaded, for offline (R82PlaylistsOffline).
    private struct Saved: Codable { var list: [PlaylistSummary]; var favourites: Components.Schemas.FavoritesSummaryDto? }
    private static var file: URL {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0].appending(path: "Offline", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d.appending(path: "playlists.json")
    }

    init() {
        if let d = try? Data(contentsOf: Self.file), let s = try? JSONDecoder().decode(Saved.self, from: d) {
            list = s.list; favourites = s.favourites
        }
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
        if let list, let d = try? JSONEncoder().encode(Saved(list: list, favourites: favourites)) { try? d.write(to: Self.file, options: .atomic) }
    }

    @discardableResult
    func open(_ id: String) async -> Playlist? {
        guard let api = app?.api else { return nil }
        do {
            let p = try await api.run { try await $0.getPlaylist(path: .init(playlistId: id)).ok.body.json }
            details[id] = p
            return p
        } catch { self.error = error.localizedDescription; return nil }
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
            error = nil
            await load()
            return p
        } catch {
            self.error = error.localizedDescription
            if let id { await open(id) }
            return nil
        }
    }

    func reset() { list = nil; details = [:]; favourites = nil; try? FileManager.default.removeItem(at: Self.file) }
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
