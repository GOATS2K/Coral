import CoralIntents
import Foundation
import Observation
import os

/// Downloads: albums (and later playlists) kept on this phone to play offline.
///
/// Downloading an album creates a sync job on the server (POST /api/downloads/albums/{id}), which plans every
/// track at one quality and starts the transcodes it needs. Each track's signed link works at once: when its
/// transcode is still running, the server holds the download until it's ready. The files come through a background
/// URLSession (`DownloadSession`), so they go on while Coral is suspended. Files go to
/// Application Support/Downloads/<trackId>.<container>. The list of downloads and the files on the phone are rows in
/// the app database (DownloadStore): each change writes its own rows, off the main thread.
@MainActor @Observable
final class Downloads {
    typealias SyncJob = Components.Schemas.SyncJobDto

    struct Item: Codable, Identifiable, Hashable {
        enum Scope: String, Codable { case album, playlist, artist, track }
        var scope: Scope
        var scopeId: String
        var title: String
        /// "Album", "EP", "Single", "Playlist": the list's subtitle starts with it.
        var kind: String
        var artistLine: String
        var artwork: Artwork?
        /// "original" or "aac:320".
        var quality: String
        var jobId: String?
        var entries: [Entry]
        var added: Date
        var id: String { "\(scope.rawValue):\(scopeId)" }
    }

    struct Entry: Codable, Hashable {
        var track: Track
        var container: String?
        var size: Int64?
        /// The server's status: Ready, Queued, Transcoding, Failed or Unavailable.
        var status: String
        var link: String?
        var error: String?
    }

    private(set) var items: [Item] = [] { didSet { cache = nil } }
    /// Bumped when a file lands or goes, so views asking local() update.
    private(set) var onDisk = 0 { didSet { cache = nil } }
    /// The files in the Downloads folder: track id → container → size in bytes. Recorded when a file lands or is
    /// removed, and checked against the folder once per launch (DownloadStore).
    @ObservationIgnored private var files: [String: [String: Int64]] = [:]
    /// Bytes the files in the Downloads folder take: the sum of `files`, kept as they land and go.
    private(set) var bytesOnDisk: Int64 = 0
    /// Free and total space on the phone, read off the main thread (`readVolume()`).
    private(set) var volume: Volume?
    /// Each file's URL, built once (`local(_:)` is asked per row in view bodies).
    @ObservationIgnored private var urls: [String: URL] = [:]
    /// What's on the phone and each item's counts, queue and lists, built once per change to `items` or `onDisk`.
    /// Views read it on every redraw (the pill 4 times a second), so those reads are lookups.
    @ObservationIgnored private var cache: LocalIndex?
    /// Bumped each time the cache is built, so a list made from `localTracks` knows when to build again.
    @ObservationIgnored private(set) var localGeneration = 0
    #if DEBUG
    /// How many times the cache was built (tests).
    @ObservationIgnored private(set) var cacheBuilds = 0
    /// The tracks the runner started to fetch, in order (tests).
    @ObservationIgnored var fetchesStarted: [String] = []
    /// The tracks `design(...)` puts on the phone: the cache checks these in place of files.
    @ObservationIgnored private var designFiles: Set<String>?
    #endif
    /// The tracks downloading now: the session's oldest tasks (it runs `DownloadSession.connections` at once) and any
    /// that gets bytes. The other tasks wait in the session. Changes once per file, so rows and lists can read it.
    // Set by the runner (DownloadRunner.swift), so not private(set).
    var downloadingTracks: Set<String> = []
    /// Bytes and speed of those files, a few times a second. Only the views that draw progress read it: DownloadPill,
    /// DownloadCircle and the Downloads page's DownloadingProgress.
    var transfer: Transfer?
    /// The last speed, kept for the next file's first half second (when its own speed isn't known yet).
    @ObservationIgnored var lastSpeed: Double = 0
    /// Items whose job couldn't be created, or whose transfer failed (the server is unreachable or refused).
    var failed: Set<String> = []

    @ObservationIgnored weak var app: AppModel?
    /// The file transfers (the background session; a fake in tests; nil: nothing is fetched).
    @ObservationIgnored let transport: DownloadTransport?
    /// The session's tasks, by track: started here, or still running from before a relaunch.
    @ObservationIgnored var flights: [String: Flight] = [:]
    /// Keeps Coral running while it downloads (the app's Downloads only; see `DownloadsAwake`).
    @ObservationIgnored private(set) var awake: DownloadsAwake?
    @ObservationIgnored var nextSeq = 0
    /// When a byte last came (or a task started or ended), for the idle limit.
    @ObservationIgnored var lastByte: TimeInterval = 0
    /// When `transfer` was last set (it reaches views at most 4 times a second).
    @ObservationIgnored var lastTransfer: TimeInterval = 0
    /// Items being planned again after an expired link.
    @ObservationIgnored var replanning: Set<String> = []
    @ObservationIgnored var runner: Task<Void, Never>?
    @ObservationIgnored var watchdog: Task<Void, Never>?
    @ObservationIgnored private var reader: Task<Void, Never>?
    #if DEBUG
    /// Tests: the mobile data setting without an AppModel.
    @ObservationIgnored var mobileOverride: Bool?
    /// Tests: on mobile data, without an AppModel.
    @ObservationIgnored var onMobileOverride: Bool?
    #endif
    /// The clock, for the idle limit (tests move it).
    @ObservationIgnored var now: () -> TimeInterval = { ProcessInfo.processInfo.systemUptime }
    @ObservationIgnored private(set) lazy var live = LiveDownloads(self)
    @ObservationIgnored let meter = DownloadMeter()
    @ObservationIgnored let store: DownloadStore?
    /// The Downloads folder (a temporary one in tests).
    @ObservationIgnored let folder: URL
    /// The first load from the database. Actions that need the list wait for it.
    @ObservationIgnored private var loading: Task<Void, Never>?
    /// The last `deleteAll`, until the last file is gone. New transfers wait for it.
    @ObservationIgnored private var deleting: Task<Void, Never>?
    @ObservationIgnored private var deletes = 0
    @ObservationIgnored private let defaults: UserDefaults
    /// Saved while everything is being deleted: a launch that finds it finishes the delete first.
    static let deleteMark = "deleteDownloads"

    nonisolated static let dir: URL = {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appending(path: "Downloads", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        var v = URLResourceValues(); v.isExcludedFromBackup = true
        var u = d; try? u.setResourceValues(v)
        return d
    }()

    static let log = Log.downloads

    /// `store` nil keeps nothing (tests that only set a design state). `transport` nil fetches nothing.
    init(store: DownloadStore? = .app, folder: URL = Downloads.dir, transport: DownloadTransport? = nil, defaults: UserDefaults = .standard) {
        self.store = store
        self.defaults = defaults
        self.folder = folder
        self.transport = transport
        if let link = transport as? DownloadLink { awake = DownloadsAwake(link: link, downloads: self) }
        // Coral closed in the middle of deleting everything: the rest goes before anything is listed or picked up.
        if transport != nil, defaults.bool(forKey: Self.deleteMark) { deleteEverything() }
        if store != nil || transport != nil {
            loading = Task { [weak self] in
                await self?.deleting?.value
                let loaded = await store?.load()
                // The session's tasks: from before a relaunch, they are picked up, not started again.
                let running = await transport?.running() ?? []
                guard !Task.isCancelled, let self else { return }
                if let loaded { self.loaded(loaded) }
                self.adopt(running)
                self.loading = nil
                // Ends a Live Activity kept from an earlier run when nothing is left to download.
                if transport != nil { self.live.wake() }
            }
        }
        if let transport {
            let events = transport.subscribe()
            reader = Task { [weak self] in
                for await e in events {
                    // The saved list first: a file that landed while Coral was closed must find its download.
                    await self?.ready()
                    await self?.handle(e)
                }
            }
        }
        // Set at launch: iOS may start Coral in the background just to run Stop (before any download started here).
        StopDownloadsIntent.stop = { [weak self] in
            // A launch just for Stop: the saved queue must be loaded, or Stop finds nothing and resume() downloads it.
            await self?.ready()
            self?.stopQueue()
            await self?.live.endNow()
        }
    }

    /// The saved list and files. A download started before the load ended stays first.
    private func loaded(_ l: DownloadStore.Loaded) {
        let started = Set(items.map(\.id))
        items += l.items.filter { !started.contains($0.id) }
        for f in l.files where files[f.track]?[f.container] == nil { files[f.track, default: [:]][f.container] = f.size }
        bytesOnDisk = files.values.reduce(0) { $0 + $1.values.reduce(0, +) }
        onDisk += 1
    }

    /// Waits for the first load (the saved list and the session's tasks).
    func ready() async {
        await deleting?.value
        await loading?.value
    }

    // MARK: Files

    private func file(_ e: Entry) -> URL { folder.appending(path: "\(e.track.id).\(Self.container(e))") }
    nonisolated static func file(_ e: Entry) -> URL { dir.appending(path: "\(e.track.id).\(container(e))") }

    /// A file that landed: one row, written off the main thread. Internal for tests.
    func landed(_ track: String, _ container: String, size: Int64) {
        bytesOnDisk += size - (files[track]?[container] ?? 0)
        files[track, default: [:]][container] = size
        onDisk += 1
        store?.send(.landed(.init(track: track, container: container, size: size)))
    }

    /// The entries' files are off the phone from now on: `files` and `bytesOnDisk` change at once, and the store's
    /// task deletes the files and their rows, off the main thread.
    private func deleteFiles(_ entries: [Entry]) {
        var gone: [DownloadStore.File] = [], seen = Set<String>(), changed = false
        for e in entries {
            let c = Self.container(e)
            // Every entry's file, recorded or not (a failed fetch leaves the error body under the file's name).
            guard seen.insert("\(e.track.id).\(c)").inserted else { continue }
            let size = files[e.track.id]?[c] ?? 0
            gone.append(.init(track: e.track.id, container: c, size: size))
            guard files[e.track.id]?[c] != nil else { continue }
            files[e.track.id]?[c] = nil
            if files[e.track.id]?.isEmpty == true { files[e.track.id] = nil }
            bytesOnDisk -= size
            changed = true
        }
        if changed { onDisk += 1 }
        guard !gone.isEmpty else { return }
        store?.send(.deleted(gone))
    }

    struct Volume: Equatable, Sendable {
        var free: Int64
        var total: Int64
    }

    /// Free and total space, read off the main thread (the Downloads page, when it opens and as files land).
    func readVolume() async {
        #if DEBUG
        // A design state keeps its own numbers.
        if designFiles != nil { return }
        #endif
        let v = await Task.detached(priority: .utility) { () -> Volume? in
            let keys: Set<URLResourceKey> = [.volumeAvailableCapacityForImportantUsageKey, .volumeTotalCapacityKey]
            guard let r = try? URL(fileURLWithPath: NSHomeDirectory()).resourceValues(forKeys: keys) else { return nil }
            return Volume(free: r.volumeAvailableCapacityForImportantUsage ?? 0, total: Int64(r.volumeTotalCapacity ?? 0))
        }.value
        guard !Task.isCancelled, v != volume else { return }
        volume = v
    }

    /// The cache, built if a change cleared it.
    private var built: LocalIndex {
        // Reading both keeps views that ask up to date: a finished file or a change to the items.
        _ = onDisk; _ = items
        if let cache { return cache }
        let f = files
        #if DEBUG
        let x = designFiles.map { d in Self.index(items) { t, _ in d.contains(t) } } ?? Self.index(items) { t, c in f[t]?[c] != nil }
        #else
        let x = Self.index(items) { t, c in f[t]?[c] != nil }
        #endif
        cache = x
        localGeneration += 1
        #if DEBUG
        cacheBuilds += 1
        #endif
        return x
    }

    /// The downloaded file of a track, from any download that has it.
    func local(_ trackId: String) -> URL? {
        guard let c = built.containers[trackId] else { return nil }
        let name = "\(trackId).\(c)"
        if let u = urls[name] { return u }
        let u = folder.appending(path: name)
        urls[name] = u
        return u
    }

    /// Whether any of an album's tracks is on the phone.
    func hasAlbum(_ albumId: String) -> Bool { built.albums.contains(albumId) }

    /// Every downloaded track, once each (cached with the index).
    var localTracks: [Track] { built.tracks }

    /// The artists a downloaded track credits (cached with the index).
    var localArtists: Set<String> { built.artists }

    /// The albums with a track on the phone (cached with the index).
    var localAlbums: Set<String> { built.albums }

    func isOnDisk(_ e: Entry) -> Bool { Self.onDisk(e, built.containers) }

    /// The item's summary from the cache; an item that isn't in the downloads (a copy kept after it was removed)
    /// is worked out on the spot.
    private func summary(_ i: Item) -> Summary {
        let x = built
        return x.summaries[i.id] ?? Self.summary(i, containers: x.containers)
    }

    func item(_ scope: Item.Scope, _ id: String) -> Item? { items.first { $0.scope == scope && $0.scopeId == id } }

    // MARK: Progress

    func counts(_ i: Item) -> Counts { summary(i).counts }

    /// Counts and bytes. Reads `transfer` only for the item downloading now, so only its views redraw per tick.
    func progress(_ i: Item) -> Progress {
        let s = summary(i), c = s.counts
        var p = Progress(done: c.done, total: c.total, bytesDone: s.bytesOnPhone, bytesTotal: s.bytesTotal,
                         preparing: c.preparing, failed: c.failed)
        if !downloadingTracks.isDisjoint(with: s.tracks), let t = transfer {
            p.bytesDone += t.tracks.reduce(0) { $0 + (s.tracks.contains($1.key) ? $1.value : 0) }
        }
        return p
    }

    /// Whether a file downloading now belongs to the item.
    func isActive(_ i: Item) -> Bool {
        !downloadingTracks.isEmpty && !downloadingTracks.isDisjoint(with: summary(i).tracks)
    }

    var downloading: [Item] { built.downloading }

    /// The Live Activity's queue, oldest first: items with a file still to fetch (or no job yet). One whose tracks
    /// the server couldn't prepare stays in Downloading with Retry, but isn't waited on.
    var queue: [Item] { built.queue }

    /// Stop in the Live Activity: cancels what is left of the item downloading now and of everything queued after
    /// it. Tracks already on the phone stay (Stop used to delete a finished album); an item with none is removed.
    func stopQueue() {
        for i in queue {
            let kept = i.entries.filter { isOnDisk($0) }
            guard !kept.isEmpty, let k = items.firstIndex(where: { $0.id == i.id }) else { remove(i); continue }
            cancelTransfer(of: i)
            cancelJob(i)
            items[k].entries = kept
            failed.remove(i.id)
            store?.send(.entries(item: i.id, jobId: items[k].jobId, kept))
        }
    }
    var done: [Item] { built.done }

    func size(_ i: Item) -> Int64 { summary(i).bytesTotal }

    // MARK: Actions

    func download(album: Album, tracks: [Track], quality: String) {
        let kind = switch album.type { case .ep: "EP"; case .single: "Single"; case .compilation: "Compilation"; default: "Album" }
        start(Item(scope: .album, scopeId: album.id, title: album.name, kind: kind, artistLine: album.artistLine,
                   artwork: album.artworks, quality: quality, jobId: nil,
                   entries: tracks.map { Entry(track: $0, status: "Queued") }, added: .now))
    }

    /// One track (the track menu's Download).
    func download(track t: Track, artwork: Artwork?, quality: String) {
        start(Item(scope: .track, scopeId: t.id, title: t.title, kind: "Track", artistLine: t.artistLine,
                   artwork: artwork, quality: quality, jobId: nil, entries: [Entry(track: t, status: "Queued")], added: .now))
    }

    /// Everything by an artist. The server's job lists the tracks.
    func download(artist id: String, name: String, artwork: Artwork?, quality: String) {
        start(Item(scope: .artist, scopeId: id, title: name, kind: "Artist", artistLine: "",
                   artwork: artwork, quality: quality, jobId: nil, entries: [], added: .now))
    }

    func download(playlist p: Playlist, quality: String) {
        start(Item(scope: .playlist, scopeId: p.id, title: p.name, kind: "Playlist", artistLine: "",
                   artwork: p.artworks.first, quality: quality, jobId: nil,
                   entries: p.orderedTracks.map { Entry(track: $0, status: "Queued") }, added: .now))
    }

    private func start(_ item: Item) {
        items.removeAll { $0.id == item.id }
        items.insert(item, at: 0)
        store?.send(.add(item))
        Task { await createJob(item.id) }
        // Its details and covers, for offline.
        Task { await app?.offlineLibrary.sync() }
    }

    func retry(_ i: Item) {
        failed.remove(i.id)
        Task { await createJob(i.id) }
    }

    func remove(_ i: Item) {
        let others = Set(items.filter { $0.id != i.id }.flatMap { $0.entries.map(\.track.id) })
        deleteFiles(i.entries.filter { !others.contains($0.track.id) })
        cancelTransfer(of: i)
        items.removeAll { $0.id == i.id }
        failed.remove(i.id)
        store?.send(.remove(item: i.id))
        cancelJob(i)
    }

    private func cancelJob(_ i: Item) {
        if let job = i.jobId { cancelJob(job) }
    }

    private func cancelJob(_ job: String) {
        if let api = app?.api {
            Task { _ = try? await api.run { try await $0.cancelSyncJob(path: .init(syncJobId: job)) } }
        }
    }

    /// Remove download: one track off the phone, from every download that has it.
    func removeTrack(_ trackId: String) {
        var gone: [Entry] = []
        for k in items.indices.reversed() {
            // Every entry of the track (a playlist can hold it twice), as the row delete does.
            let entries = items[k].entries.filter { $0.track.id == trackId }
            guard !entries.isEmpty else { continue }
            gone += entries
            items[k].entries.removeAll { $0.track.id == trackId }
            if items[k].entries.isEmpty { items.remove(at: k) }
        }
        deleteFiles(gone)
        store?.send(.removeTrack(trackId))
    }

    /// Remove all downloads.
    func removeAll() {
        for job in deleteAll() { cancelJob(job) }
    }

    /// Every download goes: the list at once, the files off the main thread. Returns the server's jobs, for the caller
    /// to cancel (Sign out does before its session ends).
    func deleteAll() -> [String] {
        let jobs = items.compactMap(\.jobId)
        // Before the first load ended (UI tests reset at launch): the saved list must not come back after this.
        loading?.cancel()
        loading = nil
        flights = [:]
        flightsChanged()
        items = []
        failed.removeAll()
        files = [:]
        bytesOnDisk = 0
        onDisk += 1
        deleteEverything()
        return jobs
    }

    /// Cancels the transfers and deletes the rows and Coral's files. The mark stays until the last file is gone.
    private func deleteEverything() {
        defaults.set(true, forKey: Self.deleteMark)
        // Every task, also one nothing lists.
        transport?.cancelAll()
        // The store's task empties the tables and the folder, off the main thread.
        store?.send(.clear)
        deletes += 1
        let (this, before) = (deletes, deleting)
        deleting = Task { [weak self, store, transport, defaults] in
            await self?.live.endNow()
            await before?.value
            await transport?.ended()
            store?.send(.clearFiles)
            _ = await store?.flush()
            // A later delete has its own files to wait for.
            if self.map({ $0.deletes == this }) ?? true { defaults.removeObject(forKey: Self.deleteMark) }
        }
    }

    /// Plans the item on the server and takes the tracks' links and sizes from the job.
    func createJob(_ id: String) async {
        guard let api = app?.api, let i = items.first(where: { $0.id == id }) else { return }
        do {
            let job: SyncJob = try await api.run { c in
                switch i.scope {
                case .album: try await c.syncAlbum(path: .init(albumId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .playlist: try await c.syncPlaylist(path: .init(playlistId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .artist: try await c.syncArtist(path: .init(artistId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .track: try await c.syncTrack(path: .init(trackId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                }
            }
            apply(job, to: id)
            failed.remove(id)
        } catch {
            Self.log.error("job for \(i.title, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
            failed.insert(id)
        }
        run()
    }

    private func apply(_ job: SyncJob, to id: String) {
        apply(jobId: job.id, entries: job.tracks.map { t in
            Entry(track: Track(t.track), container: t.container, size: t.fileSizeInBytes, status: t.status.rawValue, link: t.link, error: t.error)
        }, to: id)
    }

    /// The job's id and tracks on the item. Internal for tests (a job without a server).
    func apply(jobId: String, entries: [Entry], to id: String) {
        guard let k = items.firstIndex(where: { $0.id == id }) else { return }
        items[k].jobId = jobId
        items[k].entries = entries
        store?.send(.entries(item: id, jobId: jobId, entries))
    }

    /// A track that failed. Internal for tests.
    func mark(_ itemId: String, _ track: String, error: String) {
        guard let k = items.firstIndex(where: { $0.id == itemId }) else { return }
        // Every entry of the track (a playlist can hold it twice), as the row update does.
        for j in items[k].entries.indices where items[k].entries[j].track.id == track {
            items[k].entries[j].error = error
            items[k].entries[j].status = "Failed"
        }
        store?.send(.mark(item: itemId, track: track, status: "Failed", error: error))
    }

    /// Picks up where the app left off (called once signed in).
    #if DEBUG
    func liveDemo(waiting: Bool, stale: Bool = false) { live.demo(waiting: waiting, stale: stale) }

    /// Waits for the runner to end (tests).
    func runnerEnded() async { await runner?.value }

    /// Previews and shot cases: downloads in a fixed state, with `onDisk` as the tracks on the phone. Writes no
    /// files and saves nothing.
    func design(items: [Item], onDisk files: Set<String>, downloading: String?, transfer: Transfer?) {
        // A design state stays as set: the saved list doesn't replace it.
        loading?.cancel()
        loading = nil
        designFiles = files
        var seen = Set<String>()
        bytesOnDisk = items.flatMap(\.entries).filter { files.contains($0.track.id) && seen.insert($0.track.id).inserted }
            .reduce(0) { $0 + ($1.size ?? 0) }
        // Setting items clears the cache (its didSet), so the next read builds it, as after any change.
        self.items = items
        downloadingTracks = downloading.map { [$0] } ?? []
        self.transfer = transfer.map { t in
            var t = t
            if let downloading, t.tracks.isEmpty { t.tracks[downloading] = t.bytes }
            return t
        }
    }

    /// A design state's free and total space.
    func designVolume(free: Int64, total: Int64) { volume = Volume(free: free, total: total) }

    /// A file landing in a design state: the same change to `onDisk` as a real download.
    func designLand(_ track: String) {
        designFiles?.insert(track)
        onDisk += 1
    }
    #endif

    func resume() {
        Task {
            await ready()
            failed.removeAll()
            for i in items where i.jobId == nil {
                Task { await createJob(i.id) }
            }
            run()
        }
    }
}
