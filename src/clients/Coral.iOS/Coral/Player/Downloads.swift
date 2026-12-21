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
    #if DEBUG
    /// How many times the cache was built (tests).
    @ObservationIgnored private(set) var cacheBuilds = 0
    /// The tracks the runner started to fetch, in order (tests).
    @ObservationIgnored private(set) var fetchesStarted: [String] = []
    /// The tracks `design(...)` puts on the phone: the cache checks these in place of files.
    @ObservationIgnored private var designFiles: Set<String>?
    #endif
    /// The tracks downloading now: the session's oldest tasks (it runs `DownloadSession.connections` at once) and any
    /// that gets bytes. The other tasks wait in the session. Changes once per file, so rows and lists can read it.
    private(set) var downloadingTracks: Set<String> = []
    /// Bytes and speed of those files, a few times a second. Only the views that draw progress read it: DownloadPill,
    /// DownloadCircle and the Downloads page's DownloadingProgress.
    private(set) var transfer: Transfer?
    /// The last speed, kept for the next file's first half second (when its own speed isn't known yet).
    @ObservationIgnored private var lastSpeed: Double = 0
    /// Items whose job couldn't be created, or whose transfer failed (the server is unreachable or refused).
    private(set) var failed: Set<String> = []

    @ObservationIgnored weak var app: AppModel?
    /// The file transfers (the background session; a fake in tests; nil: nothing is fetched).
    @ObservationIgnored private let transport: DownloadTransport?
    /// The session's tasks, by track: started here, or still running from before a relaunch.
    @ObservationIgnored private var flights: [String: Flight] = [:]
    @ObservationIgnored private var nextSeq = 0
    /// When a byte last came (or a task started or ended), for the idle limit.
    @ObservationIgnored private var lastByte: TimeInterval = 0
    /// When `transfer` was last set (it reaches views at most 4 times a second).
    @ObservationIgnored private var lastTransfer: TimeInterval = 0
    /// Items being planned again after an expired link.
    @ObservationIgnored private var replanning: Set<String> = []
    @ObservationIgnored private var runner: Task<Void, Never>?
    @ObservationIgnored private var watchdog: Task<Void, Never>?
    @ObservationIgnored private var reader: Task<Void, Never>?
    /// The clock, for the idle limit (tests move it).
    @ObservationIgnored var now: () -> TimeInterval = { ProcessInfo.processInfo.systemUptime }
    @ObservationIgnored private(set) lazy var live = LiveDownloads(self)
    @ObservationIgnored private let meter = DownloadMeter()
    @ObservationIgnored private let store: DownloadStore?
    /// The Downloads folder (a temporary one in tests).
    @ObservationIgnored let folder: URL
    /// The first load from the database. Actions that need the list wait for it.
    @ObservationIgnored private var loading: Task<Void, Never>?

    nonisolated static let dir: URL = {
        let d = FileManager.default.urls(for: .applicationSupportDirectory, in: .userDomainMask)[0]
            .appending(path: "Downloads", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        var v = URLResourceValues(); v.isExcludedFromBackup = true
        var u = d; try? u.setResourceValues(v)
        return d
    }()

    /// A task in the session.
    struct Flight {
        var id: Int
        var item: String
        var container: String
        var bytes: Int64 = 0
        var speed: Double = 0
        /// The order it was handed to the session in (the session starts them in about this order).
        var seq: Int = 0
    }

    /// How many tasks the session holds at once. iOS starts a task made while Coral is in the background only when
    /// it chooses, so the queue is handed over ahead, while Coral runs.
    static let maxQueued = 200
    /// A transfer with no byte for this long fails, as with today's default session (the server holds a request
    /// while it transcodes). A background session doesn't apply it, so Downloads does while Coral runs.
    static let idleLimit: TimeInterval = 90

    private static let log = Logger(subsystem: "app.coral.ios", category: "downloads")

    /// `store` nil keeps nothing (tests that only set a design state). `transport` nil fetches nothing.
    init(store: DownloadStore? = .app, folder: URL = Downloads.dir, transport: DownloadTransport? = nil) {
        self.store = store
        self.folder = folder
        self.transport = transport
        if store != nil || transport != nil {
            loading = Task { [weak self] in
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
    func ready() async { await loading?.value }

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

    /// What's on the phone, built in one pass over the downloads: each track's file and container, the albums and
    /// artists with a downloaded track, and the downloaded tracks once each, in download order. A second pass gives
    /// each item's counts and bytes, and the queue and lists.
    struct LocalIndex {
        /// The container of each track's file on the phone ("audio" when the server gave none).
        var containers: [String: String] = [:]
        var albums: Set<String> = []
        var tracks: [Track] = []
        var artists: Set<String> = []
        var summaries: [String: Summary] = [:]
        var queue: [Item] = []
        var downloading: [Item] = []
        var done: [Item] = []
    }

    /// An item's counts and bytes, without the file in flight.
    struct Summary {
        var counts: Counts
        var bytesOnPhone: Int64
        var bytesTotal: Int64
        var tracks: Set<String>
    }

    /// `onPhone(track, container)`: whether that file is in the Downloads folder.
    nonisolated static func index(_ items: [Item], onPhone: (String, String) -> Bool) -> LocalIndex {
        var x = LocalIndex()
        for i in items {
            for e in i.entries where x.containers[e.track.id] == nil {
                guard onPhone(e.track.id, container(e)) else { continue }
                x.containers[e.track.id] = container(e)
                x.albums.insert(e.track.album.id)
                x.tracks.append(e.track)
                x.artists.formUnion(e.track.artists.map(\.id))
            }
        }
        for i in items {
            let s = summary(i, containers: x.containers)
            x.summaries[i.id] = s
            if s.counts.complete { x.done.append(i) } else { x.downloading.append(i) }
        }
        x.queue = items.reversed().filter { i in
            i.jobId == nil || i.entries.contains { !onDisk($0, x.containers) && $0.status != "Failed" && $0.status != "Unavailable" && $0.error == nil }
        }
        return x
    }

    nonisolated static func container(_ e: Entry) -> String { e.container ?? "audio" }

    /// The entry's own file is the one on the phone for its track.
    private nonisolated static func onDisk(_ e: Entry, _ containers: [String: String]) -> Bool {
        containers[e.track.id] == container(e)
    }

    nonisolated static func summary(_ i: Item, containers: [String: String]) -> Summary {
        var s = Summary(counts: Counts(total: i.entries.count), bytesOnPhone: 0, bytesTotal: 0, tracks: [])
        for e in i.entries {
            s.tracks.insert(e.track.id)
            s.bytesTotal += e.size ?? 0
            if onDisk(e, containers) { s.counts.done += 1; s.bytesOnPhone += e.size ?? 0; continue }
            switch e.status {
            case "Failed", "Unavailable": s.counts.failed += 1
            case "Queued", "Transcoding": s.counts.preparing += 1
            default: break
            }
        }
        return s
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

    func isOnDisk(_ e: Entry) -> Bool { Self.onDisk(e, built.containers) }

    /// The item's summary from the cache; an item that isn't in the downloads (a copy kept after it was removed)
    /// is worked out on the spot.
    private func summary(_ i: Item) -> Summary {
        let x = built
        return x.summaries[i.id] ?? Self.summary(i, containers: x.containers)
    }

    func item(_ scope: Item.Scope, _ id: String) -> Item? { items.first { $0.scope == scope && $0.scopeId == id } }

    // MARK: Progress

    /// An item's tracks by state. Changes once per file at most, so lists and menus can read it.
    struct Counts: Equatable {
        var done = 0
        var total = 0
        /// Tracks the server is still transcoding (or hasn't started).
        var preparing = 0
        var failed = 0
        var complete: Bool { done == total && total > 0 }
    }

    struct Progress {
        var done: Int
        var total: Int
        var bytesDone: Int64
        var bytesTotal: Int64
        /// Tracks the server is still transcoding (or hasn't started).
        var preparing: Int
        var failed: Int
        var complete: Bool { done == total && total > 0 }
        var fraction: Double { bytesTotal > 0 ? min(1, Double(bytesDone) / Double(bytesTotal)) : total > 0 ? Double(done) / Double(total) : 0 }
    }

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
        if let job = i.jobId, let api = app?.api {
            Task { _ = try? await api.run { try await $0.cancelSyncJob(path: .init(syncJobId: job)) } }
        }
    }

    /// Ends the item's file transfers (else they would finish and leave files nothing lists).
    private func cancelTransfer(of i: Item) {
        let tracks = Set(i.entries.map(\.track.id))
        cancelFlights { f in f.value.item == i.id || tracks.contains(f.key) }
    }

    /// Cancels the session's tasks that match, and forgets them (their cancel events are ignored).
    private func cancelFlights(where match: ((key: String, value: Flight)) -> Bool) {
        let gone = flights.filter(match)
        guard !gone.isEmpty else { return }
        for (track, f) in gone {
            transport?.cancel(f.id)
            flights[track] = nil
        }
        flightsChanged()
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

    func removeAll() {
        // Before the first load ended (UI tests reset at launch): the saved list must not come back after this.
        loading?.cancel()
        loading = nil
        for i in items { cancelJob(i) }
        // Every task, also one nothing lists.
        transport?.cancelAll()
        flights = [:]
        flightsChanged()
        items = []
        failed.removeAll()
        // The store's task empties the folder and the tables, off the main thread.
        files = [:]
        bytesOnDisk = 0
        onDisk += 1
        store?.send(.clear)
    }

    /// Plans the item on the server and takes the tracks' links and sizes from the job.
    private func createJob(_ id: String) async {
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

    // MARK: Runner

    /// Hands every missing file to the session, oldest download first (up to `maxQueued` tasks). The session runs
    /// `DownloadSession.connections` at once, also while Coral is suspended.
    func run() {
        live.wake()
        guard runner == nil else { return }
        runner = Task { [weak self] in
            // What's on the phone and in the session comes with the load: before it, every file would look missing.
            await self?.ready()
            self?.enqueue()
            self?.runner = nil
        }
    }

    /// The entry still needs its file.
    private func wanted(_ e: Entry) -> Bool {
        !isOnDisk(e) && e.link != nil && e.status != "Failed" && e.status != "Unavailable" && e.error == nil
    }

    private func enqueue() {
        guard let transport else { return }
        let mobile = mobileAllowed
        var room = Self.maxQueued - flights.count
        var started = 0
        for i in items.reversed() where room > 0 && i.jobId != nil && !failed.contains(i.id) && !replanning.contains(i.id) {
            for e in i.entries where room > 0 && flights[e.track.id] == nil && wanted(e) {
                guard let link = e.link, let url = app?.api?.rebase(link) ?? URL(string: link) else { continue }
                let tag = DownloadTag(item: i.id, track: e.track.id, container: Self.container(e))
                let id = transport.start(url, tag: tag, mobile: mobile)
                nextSeq += 1
                flights[e.track.id] = Flight(id: id, item: i.id, container: tag.container, seq: nextSeq)
                #if DEBUG
                fetchesStarted.append(e.track.id)
                #endif
                room -= 1
                started += 1
            }
        }
        if started > 0 {
            lastByte = now()
            Self.log.notice("started \(started) downloads, \(self.flights.count) in the session")
        }
        flightsChanged()
    }

    /// Tasks the session still runs at launch: kept when their file is still wanted, else cancelled.
    private func adopt(_ running: [RunningDownload]) {
        guard !running.isEmpty else { return }
        // The ones with bytes ran first.
        for r in running.sorted(by: { $0.bytes > $1.bytes }) {
            let wantedHere = items.first { $0.id == r.tag.item }?.entries.contains {
                $0.track.id == r.tag.track && Self.container($0) == r.tag.container && wanted($0)
            } ?? false
            if wantedHere, flights[r.tag.track] == nil {
                nextSeq += 1
                flights[r.tag.track] = Flight(id: r.id, item: r.tag.item, container: r.tag.container, bytes: r.bytes, seq: nextSeq)
            } else {
                transport?.cancel(r.id)
            }
        }
        Self.log.notice("picked up \(self.flights.count) downloads from the session")
        lastByte = now()
        flightsChanged()
    }

    /// The tracks downloading now, the meter and the idle watch follow `flights`.
    private func flightsChanged() {
        updateDownloading()
        if flights.isEmpty {
            transfer = nil
            meter.stop()
            watchdog?.cancel(); watchdog = nil
        } else {
            setTransfer(force: true)
            meter.start()
            watch()
        }
    }

    /// The oldest tasks, as many as the session runs at once, and every task that got bytes. None while the
    /// transfers wait for Wi-Fi: iOS holds them, and the rows say "Waiting for Wi-Fi" as before.
    private func updateDownloading() {
        if waitingForWiFi {
            if !downloadingTracks.isEmpty { downloadingTracks = [] }
            return
        }
        let oldest = flights.sorted { $0.value.seq < $1.value.seq }.prefix(DownloadSession.connections).map(\.key)
        let tracks = Set(oldest).union(flights.filter { $0.value.bytes > 0 }.keys)
        if tracks != downloadingTracks { downloadingTracks = tracks }
    }

    /// `transfer` from the flights: at most 4 times a second, unless `force` (a file started or ended).
    private func setTransfer(force: Bool = false) {
        let t = now()
        guard force || t - lastTransfer >= DownloadProgressThrottle.interval else { return }
        lastTransfer = t
        var x = Transfer(bytes: 0, speed: 0)
        for (track, f) in flights where f.bytes > 0 || f.speed > 0 {
            x.bytes += f.bytes
            x.speed += f.speed
            x.tracks[track] = f.bytes
        }
        if x.speed > 0 { lastSpeed = x.speed } else { x.speed = lastSpeed }
        if x != transfer { transfer = x }
        meter.progressWritten()
    }

    /// While Coral runs: no byte for `idleLimit` fails the transfers, as the default session did. Their items wait
    /// ("Waiting for the server") until `resume()`.
    private func watch() {
        guard watchdog == nil else { return }
        watchdog = Task { [weak self] in
            while !Task.isCancelled {
                let before = ProcessInfo.processInfo.systemUptime
                try? await Task.sleep(for: .seconds(5))
                guard !Task.isCancelled, let self else { return }
                self.checkIdle(slept: ProcessInfo.processInfo.systemUptime - before)
            }
        }
    }

    /// The transfers wait for Wi-Fi: on mobile data with "Download on mobile data" off, iOS holds them.
    private var waitingForWiFi: Bool {
        #if DEBUG
        if let onMobileOverride { return onMobileOverride && !mobileAllowed }
        #endif
        return (app?.onMobile ?? false) && !mobileAllowed
    }

    /// `slept`: how long since the last check. Internal for tests (with a moved clock).
    func checkIdle(slept: TimeInterval = 5) {
        guard !flights.isEmpty else { return }
        // Coral was suspended (the 5 s sleep took much longer): the session ran without it, so no byte reached Coral.
        // Waiting for Wi-Fi: iOS holds the tasks on purpose. Neither is a silent server: the 90 s start again.
        if slept > 15 || waitingForWiFi {
            lastByte = now()
            return
        }
        guard now() - lastByte >= Self.idleLimit else { return }
        let items = Set(flights.values.map(\.item))
        Self.log.notice("no byte for \(Int(Self.idleLimit)) s: \(self.flights.count) downloads wait")
        cancelFlights { _ in true }
        failed.formUnion(items)
        live.wake()
    }

    /// One event from the session, in order.
    private func handle(_ e: DownloadEvent) async {
        switch e {
        case .progress(let id, let tag, let t):
            guard flights[tag.track]?.id == id else { return }
            let first = flights[tag.track]?.bytes == 0
            flights[tag.track]?.bytes = t.bytes
            if first { updateDownloading() }
            if t.speed > 0 { flights[tag.track]?.speed = t.speed }
            lastByte = now()
            setTransfer()
        case .finished(let id, let tag, let status, let size):
            let current = flights[tag.track]?.id == id
            if current { flights[tag.track] = nil }
            lastByte = now()
            await finished(tag, status: status, size: size, current: current)
            flightsChanged()
            run()
        case .failed(let id, let tag, let cancelled, let message):
            // A task cancelled here was forgotten already; one from before a relaunch has no flight either.
            guard flights[tag.track]?.id == id else { return }
            flights[tag.track] = nil
            flightsChanged()
            if cancelled { return }
            Self.log.error("\(tag.fileName, privacy: .public): \(message, privacy: .public)")
            // Offline or the server went away: stop the item and try again later.
            failed.insert(tag.item)
            live.wake()
        case .allDelivered:
            // The rows of the files that landed are written before iOS suspends Coral again.
            _ = await store?.flush()
            await live.refresh()
            BackgroundEvents.finish()
        }
    }

    /// The server's answer for a file.
    /// `current`: the task is the track's flight (started here or adopted at launch). A file is kept from any task;
    /// an error only counts from the current one. A cancelled or replaced task (its link expired with the others)
    /// would plan the item again, or fail a track whose new task runs.
    private func finished(_ tag: DownloadTag, status: Int, size: Int64, current: Bool) async {
        let entry = items.first { $0.id == tag.item }?.entries.first { $0.track.id == tag.track && Self.container($0) == tag.container }
        let wantedElsewhere = items.contains { $0.entries.contains { $0.track.id == tag.track && Self.container($0) == tag.container } }
        guard status == 200 else {
            let title = entry?.track.title ?? tag.track
            Self.log.error("\(title, privacy: .public): HTTP \(status)")
            PlayLog.add("download \(tag.track) “\(title)”: HTTP \(status)")
            guard current else { return }
            guard entry != nil else { return }
            // An expired link, or a job the server forgot: plan again.
            if status == 403 || status == 404 || status == 410 { await replan(tag.item) } else { mark(tag.item, tag.track, error: "HTTP \(status)") }
            return
        }
        guard wantedElsewhere else {
            // Removed or stopped while it downloaded: the file goes too.
            store?.send(.deleted([.init(track: tag.track, container: tag.container, size: size)]))
            return
        }
        landed(tag.track, tag.container, size: size)
        Self.log.notice("saved \(tag.fileName, privacy: .public)")
    }

    /// Plans an item again (its links expired). Its other tasks hold the same old links: they go, and the new
    /// links start.
    private func replan(_ id: String) async {
        guard replanning.insert(id).inserted else { return }
        cancelFlights { $0.value.item == id }
        await createJob(id)
        replanning.remove(id)
        run()
    }

    /// The requests may use mobile data and Low Data Mode ("Download on mobile data"). On mobile data with it off,
    /// iOS holds the tasks and the Live Activity says "Waiting for Wi-Fi" (the app's own check).
    private var mobileAllowed: Bool {
        #if DEBUG
        if let mobileOverride { return mobileOverride }
        #endif
        return app?.downloadOnMobile ?? true
    }

    #if DEBUG
    /// Tests: the mobile data setting without an AppModel.
    @ObservationIgnored var mobileOverride: Bool?
    /// Tests: on mobile data, without an AppModel.
    @ObservationIgnored var onMobileOverride: Bool?
    #endif

    /// "Download on mobile data" changed: the open tasks are made again with the new setting.
    func mobileChanged() {
        cancelFlights { _ in true }
        run()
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
