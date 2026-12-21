import CoralIntents
import Foundation
import Observation

/// Downloads: albums (and later playlists) kept on this phone to play offline.
///
/// Downloading an album creates a sync job on the server (POST /api/downloads/albums/{id}), which plans every
/// track at one quality and starts the transcodes it needs. Each track's signed link works at once: when its
/// transcode is still running, the server holds the download until it's ready. Files go to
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
    /// The track downloading now. Changes once per file, so rows and lists can read it.
    private(set) var downloadingTrack: String?
    /// Bytes and speed of that file, a few times a second (`DownloadProgressThrottle`). Only the views that draw
    /// progress read it: DownloadPill, DownloadCircle and the Downloads page's DownloadingProgress.
    private(set) var transfer: Transfer?
    /// The last speed, kept for the next file's first half second (when its own speed isn't known yet).
    @ObservationIgnored private var lastSpeed: Double = 0
    /// Items whose job couldn't be created (the server is unreachable or refused).
    private(set) var failed: Set<String> = []

    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private var runner: Task<Void, Never>?
    /// The file transfer running now, so Stop and Cancel can end it (it doesn't follow Task cancellation).
    @ObservationIgnored private var current: (track: String, task: URLSessionTask)?
    @ObservationIgnored private lazy var live = LiveDownloads(self)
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

    /// `store` nil keeps nothing (tests that only set a design state).
    init(store: DownloadStore? = .app, folder: URL = Downloads.dir) {
        self.store = store
        self.folder = folder
        if let store {
            loading = Task { [weak self] in
                let loaded = await store.load()
                guard !Task.isCancelled else { return }
                self?.loaded(loaded)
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
        loading = nil
    }

    /// Waits for the first load.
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
        if let t = downloadingTrack, s.tracks.contains(t) { p.bytesDone += transfer?.bytes ?? 0 }
        return p
    }

    /// Whether the file downloading now belongs to the item.
    func isActive(_ i: Item) -> Bool {
        guard let t = downloadingTrack else { return false }
        return summary(i).tracks.contains(t)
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

    /// Ends the file transfer if it belongs to the item (else it would finish and leave a file nothing lists).
    private func cancelTransfer(of i: Item) {
        guard let c = current, i.entries.contains(where: { $0.track.id == c.track }) else { return }
        c.task.cancel()
        finish(c.track)
        current = nil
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
        for i in items {
            cancelTransfer(of: i)
            cancelJob(i)
        }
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
            console("job for \(i.title) failed: \(error.localizedDescription)")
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

    /// Downloads every missing file, one at a time, oldest download first.
    func run() {
        live.wake()
        guard runner == nil else { return }
        meter.start()
        runner = Task { [weak self] in
            // What's on the phone comes with the load: before it, every file would look missing and download again.
            await self?.ready()
            while let self, let next = self.nextEntry() {
                await self.fetch(next.item, next.entry)
            }
            self?.meter.stop()
            self?.runner = nil
        }
    }

    /// Ends the track's progress (its file landed, failed or was cancelled).
    private func finish(_ track: String) {
        guard downloadingTrack == track else { return }
        downloadingTrack = nil
        transfer = nil
    }

    private func nextEntry() -> (item: String, entry: Entry)? {
        if let app, app.onMobile, !app.downloadOnMobile { return nil }
        for i in items.reversed() where i.jobId != nil && !failed.contains(i.id) {
            if let e = i.entries.first(where: { !isOnDisk($0) && $0.link != nil && $0.status != "Failed" && $0.status != "Unavailable" && $0.error == nil }) {
                return (i.id, e)
            }
        }
        return nil
    }

    private func fetch(_ itemId: String, _ e: Entry) async {
        guard let link = e.link, let url = app?.api?.rebase(link) ?? URL(string: link) else { return }
        let dest = file(e)
        let track = e.track.id
        #if DEBUG
        fetchesStarted.append(track)
        #endif
        // Active from the start: the server can hold the request while it transcodes, before any byte arrives.
        downloadingTrack = track
        transfer = Transfer(bytes: 0, speed: lastSpeed)
        let throttle = DownloadProgressThrottle(started: ProcessInfo.processInfo.systemUptime)
        do {
            let (resp, size) = try await Self.download(url, to: dest, throttle: throttle, onStart: { [weak self] task in
                Task { @MainActor in if self?.downloadingTrack == track { self?.current = (track, task) } }
            }) { [weak self] t in
                Task { @MainActor in
                    guard let self, self.downloadingTrack == track else { return }
                    let speed = t.speed > 0 ? t.speed : self.lastSpeed
                    self.lastSpeed = speed
                    self.transfer = Transfer(bytes: t.bytes, speed: speed)
                    self.meter.progressWritten()
                }
            }
            let code = (resp as? HTTPURLResponse)?.statusCode ?? 0
            guard code == 200 else {
                // The move replaced any earlier file of this track and container: it's gone too.
                deleteFiles([e])
                console("\(e.track.title): HTTP \(code)")
                PlayLog.add("download \(e.track.id) “\(e.track.title)” from \(PlayLog.strip(url)): HTTP \(code)")
                // An expired link, or a job the server forgot: plan again.
                finish(track)
                if code == 403 || code == 404 || code == 410 { await createJob(itemId) } else { mark(itemId, track, error: "HTTP \(code)") }
                return
            }
            if current?.track == track { current = nil }
            landed(track, Self.container(e), size: size)
            console("saved \(dest.lastPathComponent)")
            finish(track)
        } catch {
            if current?.track == track { current = nil }
            finish(track)
            // Stop or Cancel ended it: nothing to retry.
            if (error as? URLError)?.code == .cancelled { console("\(e.track.title): cancelled"); return }
            console("\(e.track.title): \(error.localizedDescription)")
            // Offline or the server went away: stop and try again later.
            failed.insert(itemId)
        }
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
        downloadingTrack = downloading
        self.transfer = transfer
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

    private func console(_ s: String) { NSLog("[Downloads] %@", s) }
}

extension Downloads {
    /// Downloads to `dest`, reporting bytes received through `throttle` (a few times a second). URLSession's async
    /// download(from:delegate:) never calls the delegate's didWriteData (checked: 0 calls on a 40 MB file), which left
    /// every row at "Waiting" with no progress; a download task's countOfBytesReceived does report, once per chunk.
    nonisolated static func download(_ url: URL, to dest: URL, throttle: DownloadProgressThrottle,
                                     onStart: @escaping @Sendable (URLSessionTask) -> Void,
                                     onProgress: @escaping @Sendable (Transfer) -> Void) async throws -> (URLResponse, Int64) {
        let box = ObservationBox()
        defer { box.observation?.invalidate() }
        return try await withCheckedThrowingContinuation { c in
            let task = NetworkLimits.downloads.downloadTask(with: url) { tmp, resp, err in
                // The temporary file is deleted when this handler returns: move it first.
                if let err { c.resume(throwing: err); return }
                guard let tmp, let resp else { c.resume(throwing: URLError(.badServerResponse)); return }
                do {
                    try? FileManager.default.removeItem(at: dest)
                    try FileManager.default.moveItem(at: tmp, to: dest)
                    // Its size, read here off the main thread, is recorded with the file.
                    let size = (try? FileManager.default.attributesOfItem(atPath: dest.path)[.size] as? NSNumber)?.int64Value ?? 0
                    c.resume(returning: (resp, size))
                } catch { c.resume(throwing: error) }
            }
            box.observation = task.observe(\.countOfBytesReceived) { t, _ in
                if let p = throttle.take(t.countOfBytesReceived, at: ProcessInfo.processInfo.systemUptime) { onProgress(p) }
            }
            onStart(task)
            task.resume()
        }
    }
}

private final class ObservationBox: @unchecked Sendable { var observation: NSKeyValueObservation? }
