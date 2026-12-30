import Foundation
import Observation

typealias PlaylistSummary = Components.Schemas.PlaylistSummaryDto
extension PlaylistSummary: Identifiable {}

/// The signed-in user's playlists, shared by the Playlists tab, playlist pages and Add to playlist.
/// Every change goes to the server, which answers with the updated playlist; the list is reloaded from it.
@MainActor @Observable
final class Playlists {
    private(set) var list: [PlaylistSummary]? { didSet { sortedLists = [:] } }
    /// Opened playlists, by id: the page and Add to playlist ("Already in it") read these. Each one's entries are
    /// kept in position order (`ordered`), so pages don't sort them.
    private(set) var details: [String: Playlist] = [:]
    /// `list` in each Playlists tab sort that was asked for, made once per list.
    @ObservationIgnored private var sortedLists: [String: [PlaylistSummary]] = [:]
    private(set) var favourites: Components.Schemas.FavoritesSummaryDto?
    /// The last error, for the page to show.
    var error: String?
    /// Playlists whose last open didn't reach the server (in time). The page keeps what it has and shows
    /// "Couldn’t reach <server>." above it, or the page error with nothing to show.
    private(set) var openFailed: Set<String> = []
    @ObservationIgnored weak var app: AppModel?
    /// By playlist: the moves being saved.
    @ObservationIgnored private var moves: [String: Moves] = [:]
    /// By playlist: goes up when a change is sent and when it is answered. `open` drops an answer it asked for before
    /// that: it can be older than the change, and would undo it on the page.
    @ObservationIgnored private var changes: [String: Int] = [:]

    /// Moves in one playlist that are saved one after another, so the server gets them in order.
    private struct Moves {
        /// A failed save ends the run: the moves waiting in it are dropped.
        let run = UUID()
        /// The playlist as the server last sent it. A failed save puts it back.
        var saved: Playlist
        /// The newest move, and the queue after it (nil: the queue isn't this playlist's).
        var last = UUID()
        var queue: Player.QueueOrder?
        /// How many times a move found the queue changed since the move before it.
        var edits = 0
        var task: Task<Void, Never>?
    }

    /// What older builds kept in Offline/playlists.json; `LibraryImport` reads it once.
    struct Saved: Codable {
        var list: [PlaylistSummary]
        var favourites: Components.Schemas.FavoritesSummaryDto?
        var details: [String: Playlist]?
    }

    /// Where the list and the opened playlists are saved (task 105: a page opens at once on a poor network and
    /// offline). Tests give their own store, or none.
    @ObservationIgnored private let store: LibraryStore?
    #if DEBUG
    @ObservationIgnored private var designed = false
    #endif

    /// Starts empty: `apply` sets what's saved once the store has loaded it, off the main thread.
    init(store: LibraryStore?) { self.store = store }

    /// What's saved, at launch. A list or playlist loaded since launch stays.
    func apply(list saved: [PlaylistSummary]?, favourites savedFavourites: Components.Schemas.FavoritesSummaryDto?, details savedDetails: [String: Playlist]) {
        #if DEBUG
        if designed { return }
        #endif
        if list == nil, let saved { list = saved }
        if favourites == nil, let savedFavourites { favourites = savedFavourites }
        let fresh = savedDetails.filter { details[$0.key] == nil }.mapValues(Self.ordered)
        if !fresh.isEmpty { details.merge(fresh) { old, _ in old } }
    }

    /// What a playlist page shows before (or without) the server: the playlist as last opened, or one built from
    /// its download.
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
        guard let app, let api = app.api, !app.reachability.offline else { return }
        async let summary = try? api.run { try await $0.favoritesSummary().ok.body.json }
        do {
            list = try await api.run { try await $0.getPlaylists().ok.body.json }
            error = nil
        } catch { self.error = error.localizedDescription }
        favourites = await summary ?? favourites
        if let list { store?.send(.playlists(list, favourites: favourites)) }
    }

    /// Asks the server for a playlist, for at most `firstLoadTimeout`. Offline it doesn't ask: the page shows
    /// `local(id)`. A failure keeps what's saved and marks the playlist in `openFailed`.
    @discardableResult
    func open(_ id: String) async -> Playlist? {
        guard let api = app?.api else { return local(id) }
        return await open(id) { try await api.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.getPlaylist(path: .init(playlistId: id)).ok.body.json } }
    }

    /// `open` with the request passed in (tests give their own).
    func open(_ id: String, fetch: @escaping @Sendable () async throws -> Playlist) async -> Playlist? {
        guard let app, !app.reachability.offline else { return local(id) }
        let asked = changes[id]
        do {
            let p = Self.ordered(try await fetch())
            // The change's own answer is newer, and a change that failed asks again.
            if changes[id] == asked { received(p) }
            return local(id)
        } catch {
            guard !Task.isCancelled else { return local(id) }
            self.error = error.localizedDescription
            openFailed.insert(id)
            if local(id) != nil { Log.library.error("playlist \(id, privacy: .public): \(error.localizedDescription, privacy: .public), showing what's saved") }
            return local(id)
        }
    }

    /// New playlist, optionally starting with tracks.
    func create(name: String, tracks: [Track] = []) async -> Playlist? {
        await change(nil) { c in
            try await c.createPlaylist(body: .json(.init(name: name, trackIds: tracks.isEmpty ? nil : tracks.map(\.id)))).created.body.json
        }
    }

    func rename(_ id: String, to name: String) async {
        _ = await change(id) { try await $0.updatePlaylist(path: .init(playlistId: id), body: .json(.init(name: name))).ok.body.json }
    }

    func delete(_ id: String) async {
        guard let api = app?.api else { return }
        list?.removeAll { $0.id == id }
        details[id] = nil
        moves[id] = nil
        store?.send(.removePlaylist(id))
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
        _ = await change(id) { try await $0.removePlaylistTrack(path: .init(playlistId: id, playlistTrackId: entry.id)).ok.body.json }
    }

    /// Moves an entry to a 0-based position, as `List.onMove` reports it: at once on the page and in the queue that
    /// plays this playlist, then on the server. A failed save puts both back and says so.
    func move(_ entry: PlaylistTrack, in id: String, to position: Int) async {
        guard let api = app?.api else { return }
        await move(entry, in: id, to: position) {
            try await api.run {
                try await $0.setPlaylistTrackPosition(path: .init(playlistId: id, playlistTrackId: entry.id), body: .json(.init(position: Int32(position)))).ok.body.json
            }
        } reload: { [weak self] in await self?.open(id) }
    }

    /// `move` with the requests passed in (tests give their own).
    func move(_ entry: PlaylistTrack, in id: String, to position: Int, save: @escaping () async throws -> Playlist,
              reload: @escaping () async -> Playlist?) async {
        guard let before = details[id], let from = before.tracks.firstIndex(where: { $0.id == entry.id }),
              before.tracks.indices.contains(position), from != position else { return }
        var p = before
        p.tracks.insert(p.tracks.remove(at: from), at: position)
        for i in p.tracks.indices { p.tracks[i].position = Int32(i) }
        details[id] = p
        let queue = app?.player?.follow(playlist: id, from: before.tracks, to: p.tracks)

        var m = moves[id] ?? Moves(saved: before)
        if m.task != nil, queue?.before != m.queue { m.edits += 1 }
        let (run, move, earlier, edits) = (m.run, UUID(), m.task, m.edits)
        m.last = move
        m.queue = queue?.after
        let task = Task {
            await earlier?.value
            guard moves[id]?.run == run else { return }
            do {
                let p = Self.ordered(try await save())
                guard moves[id]?.run == run else { return }
                error = nil
                // Later moves wait: the page and the queue already show them.
                guard moves[id]?.last == move else { return received(p) }
                moves[id] = nil
                follow(p)
                received(p)
                await load()
            } catch {
                guard let m = moves[id], m.run == run else { return }
                Log.library.error("move in playlist \(id, privacy: .public): \(error.localizedDescription, privacy: .public)")
                self.error = error.localizedDescription
                moves[id] = nil
                // A queue that changed after this move, also between two moves, only takes the playlist's old order.
                if m.edits != edits || app?.player?.restore(queue?.before, ifStill: m.queue) != true { follow(m.saved) }
                details[id] = m.saved
                app?.nav.toast = Toast(symbol: "exclamationmark.circle", title: "Couldn’t move \(entry.track.title)")
                // The save can have reached the server all the same: its order counts.
                if let p = await reload(), moves[id] == nil { follow(p, from: m.saved) }
            }
        }
        m.task = task
        moves[id] = m
        await task.value
    }

    /// The queue takes the order of `p` where it differs from the order shown.
    private func follow(_ p: Playlist, from shown: Playlist? = nil) {
        guard let shown = shown ?? details[p.id] else { return }
        let (old, new) = (shown.tracks.map(\.id), p.tracks.map(\.id))
        let both = Set(old).intersection(new)
        guard old.filter(both.contains) != new.filter(both.contains) else { return }
        _ = app?.player?.follow(playlist: p.id, from: shown.tracks, to: p.tracks)
    }

    /// Keeps a playlist the server sent. While moves are being saved the page keeps their order.
    private func received(_ p: Playlist) {
        if moves[p.id] != nil { moves[p.id]?.saved = p } else { details[p.id] = p }
        openFailed.remove(p.id)
        store?.send(.playlist(p))
    }

    /// The playlist with its entries in position order. A list already in order (the server sends one) is only
    /// checked, in one pass.
    nonisolated static func ordered(_ p: Playlist) -> Playlist {
        guard zip(p.tracks, p.tracks.dropFirst()).contains(where: { $0.position > $1.position }) else { return p }
        var p = p
        p.tracks.sort { $0.position < $1.position }
        return p
    }

    /// The list in the Playlists tab's sort: Recently changed (the default), Recently added, or Name.
    func sorted(by sort: String) -> [PlaylistSummary] {
        // Read on every call, so a view that asks follows the list.
        let list = self.list
        if let s = sortedLists[sort] { return s }
        let s = Self.sort(list ?? [], by: sort)
        sortedLists[sort] = s
        return s
    }

    nonisolated static func sort(_ list: [PlaylistSummary], by sort: String) -> [PlaylistSummary] {
        switch sort {
        case "name": list.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        case "added": list.sorted { $0.createdAt > $1.createdAt }
        default: list.sorted { $0.updatedAt > $1.updatedAt }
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
        if let id { changes[id, default: 0] += 1 }
        do {
            let p = Self.ordered(try await api.run(call))
            changes[p.id, default: 0] += 1
            received(p)
            error = nil
            await load()
            return p
        } catch {
            self.error = error.localizedDescription
            if let id {
                changes[id, default: 0] += 1
                await open(id)
            }
            return nil
        }
    }

    #if DEBUG
    /// Previews and shot cases: an opened playlist, no server.
    func design(_ p: Playlist) { designed = true; details[p.id] = Self.ordered(p) }
    #endif

    func reset() {
        list = nil; details = [:]; moves = [:]; openFailed = []; favourites = nil
        // After any write still queued (the store writes in order), so the old account's playlists don't come back.
        store?.send(.clearPlaylists)
    }
}

extension Playlist {
    /// Tracks in playlist order.
    var orderedTracks: [Track] { tracks.sorted { $0.position < $1.position }.map(\.track) }
}

/// A glass pill above the mini player after Play next, Add to queue or Add to playlist,
/// with Undo when the change can be taken back.
struct QueueNotice: Equatable, Identifiable {
    let id = UUID()
    var artwork: Artwork?
    var text: String
    /// The queue item Undo removes.
    var undo: UUID?
    /// Or the playlist a track was just added to: Undo removes it again.
    var undoPlaylist: PlaylistAdd?
    /// Or a track hidden from recommendations: Undo hides the track again, or recommends it again.
    var undoRecommend: RecommendUndo? = nil
    /// Or what a tracklist's notice offers: Undo, or Go to tracklist.
    var tracklist: TracklistAction?
    /// Show the whole line (no 220pt cap): "Can’t save your rating. Try again."
    var whole = false
    /// Show the round cover. A notice about no one track has none.
    var cover = true
    var wide: Bool { whole || undoRecommend != nil || !cover }
}

struct PlaylistAdd: Equatable {
    let playlistId: String
    let trackId: String
}

/// A short notice over the page: an icon, a line and a smaller line. It goes after a few seconds.
struct Toast: Equatable, Identifiable {
    let id = UUID()
    var symbol: String
    var title: String
    var detail: String?
    /// Kept whole after the title, which alone is shortened to fit two lines (" isn't downloaded").
    var suffix: String? = nil
}

/// "New playlist", optionally starting with a track (from Add to playlist).
struct NewPlaylistRequest: Identifiable {
    let id = UUID()
    var seed: Track?
}
