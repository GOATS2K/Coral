import XCTest
@testable import Coral
import CoralIntents

/// The downloads in the app database: the one-time import of index.json, a relaunch, one row per finished track,
/// and the bytes on the phone. Each test has its own database and Downloads folder in a temporary folder.
@MainActor
final class DownloadStoreTests: XCTestCase {
    private typealias Item = Downloads.Item
    private typealias Entry = Downloads.Entry

    private var root: URL!
    private var folder: URL { root.appending(path: "Downloads", directoryHint: .isDirectory) }
    private var database: URL { root.appending(path: "Coral.sqlite") }
    private var indexJSON: URL { folder.appending(path: "index.json") }

    override func setUp() async throws {
        root = FileManager.default.temporaryDirectory.appending(path: "DownloadStoreTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() async throws { try? FileManager.default.removeItem(at: root) }

    private static func track(_ n: Int) -> Track { DownloadProgressDesign.track(n) }

    private static func entry(_ n: Int, container: String? = "flac", status: String = "Ready", error: String? = nil) -> Entry {
        Entry(track: track(n), container: container, size: Int64(n) * 100, status: status, link: "https://coral/l/\(n)", error: error)
    }

    private static func item(_ scope: Item.Scope, _ id: String, jobId: String? = "job", _ entries: [Entry]) -> Item {
        Item(scope: scope, scopeId: id, title: "Title \(id)", kind: "Album", artistLine: "Artist", artwork: nil, quality: "original",
             jobId: jobId, entries: entries, added: Date(timeIntervalSince1970: 1_700_000_000))
    }

    /// Newest first, as index.json kept them. The playlist holds track 2 twice; track 5 has no container.
    private static let saved: [Item] = [
        item(.track, "t9", [entry(9)]),
        item(.playlist, "p1", [entry(2), entry(3, status: "Failed", error: "HTTP 500"), entry(2), entry(5, container: nil)]),
        item(.album, "a1", [entry(1), entry(2), entry(4, status: "Transcoding")]),
        item(.artist, "ar1", jobId: nil, []),
    ]

    private func write(_ name: String, bytes: Int) throws {
        try Data(repeating: 7, count: bytes).write(to: folder.appending(path: name))
    }

    /// The files in the folder and their sizes, as the old `bytesOnDisk` counted them.
    private func folderBytes() throws -> Int64 {
        try FileManager.default.contentsOfDirectory(at: folder, includingPropertiesForKeys: [.fileSizeKey])
            .filter { $0.lastPathComponent != "index.json" }
            .reduce(0) { $0 + Int64(try $1.resourceValues(forKeys: [.fileSizeKey]).fileSize ?? 0) }
    }

    private func open() async -> (DownloadStore, Downloads) {
        let store = DownloadStore(database: database, folder: folder)
        let d = Downloads(store: store, folder: folder)
        await d.ready()
        return (store, d)
    }

    /// index.json as an older build wrote it: tracks without `sortIndex` or `genres` (task 152).
    private func writeOldIndex(_ items: [Item]) throws {
        var json = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(items)) as? [[String: Any]])
        for k in json.indices {
            var entries = json[k]["entries"] as? [[String: Any]] ?? []
            for j in entries.indices {
                var t = entries[j]["track"] as? [String: Any] ?? [:]
                t["sortIndex"] = nil; t["genres"] = nil
                entries[j]["track"] = t
            }
            json[k]["entries"] = entries
        }
        try JSONSerialization.data(withJSONObject: json).write(to: indexJSON)
    }

    func testIndexJsonIsImportedOnceAndDeleted() async throws {
        try writeOldIndex(Self.saved)
        try write("design-track-1.flac", bytes: 1_000)
        try write("design-track-2.flac", bytes: 2_000)
        try write("design-track-5.audio", bytes: 500)
        // Track 9's file is at another quality than its entry: kept and counted, but not this entry's file.
        try write("design-track-9.m4a", bytes: 900)
        let expected = try XCTUnwrap(SavedJSON.decode([Item].self, from: Data(contentsOf: indexJSON)))

        var (store, d) = await open()
        XCTAssertEqual(d.items, expected, "every download and entry, in the same order")
        XCTAssertEqual(d.items.map(\.id), ["track:t9", "playlist:p1", "album:a1", "artist:ar1"])
        XCTAssertFalse(FileManager.default.fileExists(atPath: indexJSON.path), "index.json is deleted after the import")
        for n in [1, 2, 5] { XCTAssertNotNil(d.local("design-track-\(n)"), "track \(n) stays on the phone") }
        XCTAssertNil(d.local("design-track-9"))
        XCTAssertNil(d.local("design-track-4"))
        XCTAssertEqual(d.bytesOnDisk, 4_400)
        XCTAssertEqual(d.bytesOnDisk, try folderBytes())
        XCTAssertEqual(d.counts(d.items[1]), Downloads.Counts(done: 3, total: 4, preparing: 0, failed: 1))
        XCTAssertEqual(d.counts(d.items[2]), Downloads.Counts(done: 2, total: 3, preparing: 1, failed: 0))
        // Nothing on the phone is downloaded again: the queue holds only items with a missing file.
        XCTAssertEqual(d.queue.map(\.id), ["artist:ar1", "album:a1", "track:t9"])
        XCTAssertEqual(try FileManager.default.contentsOfDirectory(atPath: folder.path).count, 4, "the audio files are untouched")
        await store.close()

        // A second launch imports nothing again.
        (store, d) = await open()
        XCTAssertEqual(d.items, expected)
        await store.close()

        // An index.json back in the folder (an older build ran in between) adds only the downloads that are new.
        var again = Self.saved
        again[0].title = "Changed"
        try writeOldIndex([Self.item(.album, "late", [Self.entry(30)])] + again)
        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), ["album:late"] + expected.map(\.id))
        XCTAssertEqual(d.items[1].title, "Title t9", "a download already in the database stays as it is")
        XCTAssertFalse(FileManager.default.fileExists(atPath: indexJSON.path))
        await store.close()
    }

    func testAnIndexJsonThatCantBeReadIsKept() async throws {
        try Data("not json".utf8).write(to: indexJSON)
        let (store, d) = await open()
        XCTAssertTrue(d.items.isEmpty)
        XCTAssertTrue(FileManager.default.fileExists(atPath: indexJSON.path), "kept for a later build")
        XCTAssertEqual(d.bytesOnDisk, 0, "index.json is no download")
        await store.close()
    }

    func testDownloadsSurviveARelaunch() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        d.download(track: Self.track(2), artwork: nil, quality: "aac:320")
        d.download(track: Self.track(3), artwork: nil, quality: "original")
        d.mark("track:design-track-1", "design-track-1", error: "HTTP 500")
        try write("design-track-2.audio", bytes: 321)
        d.landed("design-track-2", "audio", size: 321)
        let before = d.items
        await store.close()

        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), before.map(\.id))
        XCTAssertEqual(d.items.map(\.quality), ["original", "aac:320", "original"])
        XCTAssertEqual(d.items[2].entries.first?.status, "Failed")
        XCTAssertEqual(d.items[2].entries.first?.error, "HTTP 500")
        XCTAssertNotNil(d.local("design-track-2"))
        XCTAssertTrue(d.counts(d.items[1]).complete)
        XCTAssertEqual(d.bytesOnDisk, 321)

        // A removed track is gone after the next launch too.
        d.removeTrack("design-track-2")
        await store.close()
        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), ["track:design-track-3", "track:design-track-1"])
        XCTAssertEqual(d.bytesOnDisk, 0)
        await store.close()
    }

    func testAFinishedTrackWritesOneRowOffTheMainThread() async throws {
        let (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        let before = await store.flush()
        try write("design-track-1.audio", bytes: 64)
        d.landed("design-track-1", "audio", size: 64)
        let after = await store.flush()
        XCTAssertEqual(after.changes - before.changes, 1, "one row")
        XCTAssertEqual(after.writes - before.writes, 1)
        XCTAssertEqual(after.writesOnMain, 0, "no write ran on the main thread")
        XCTAssertGreaterThan(after.writes, 0)
        await store.close()
    }

    func testBytesOnDiskFollowsTheFiles() async throws {
        let (store, d) = await open()
        // Remove all knows Coral's files by their Guids.
        let tracks = (1...3).map { n in
            var t = Self.track(n)
            t.id = String(format: "00000000-0000-0000-0000-%012d", n)
            return t
        }
        d.download(track: tracks[0], artwork: nil, quality: "original")
        d.download(track: tracks[1], artwork: nil, quality: "original")
        d.download(track: tracks[2], artwork: nil, quality: "original")
        for (n, size) in [(1, 1_000), (2, 2_000), (3, 3_000)] {
            try write("\(tracks[n - 1].id).audio", bytes: size)
            d.landed(tracks[n - 1].id, "audio", size: Int64(size))
        }
        XCTAssertEqual(d.bytesOnDisk, 6_000)
        XCTAssertEqual(d.bytesOnDisk, try folderBytes(), "after a download")

        d.removeTrack(tracks[1].id)
        XCTAssertEqual(d.bytesOnDisk, 4_000, "at once, before the file is gone")
        _ = await store.flush()
        XCTAssertEqual(d.bytesOnDisk, try folderBytes(), "after a removed track")

        d.remove(try XCTUnwrap(d.item(.track, tracks[0].id)))
        XCTAssertEqual(d.bytesOnDisk, 3_000)
        _ = await store.flush()
        XCTAssertEqual(d.bytesOnDisk, try folderBytes(), "after a removed download")

        d.removeAll()
        XCTAssertEqual(d.bytesOnDisk, 0)
        await d.ready()
        let stats = await store.flush()
        XCTAssertEqual(try folderBytes(), 0, "after Remove all")
        XCTAssertEqual(stats.writesOnMain, 0, "written off the main thread")
        await store.close()
        let (again, reopened) = await open()
        XCTAssertTrue(reopened.items.isEmpty)
        XCTAssertEqual(reopened.bytesOnDisk, 0)
        await again.close()
    }

    /// A playlist holding a track twice loses both entries, in memory and in its rows.
    func testRemoveTrackTakesEveryEntryOfIt() async throws {
        try writeOldIndex([Self.item(.playlist, "p1", [Self.entry(1), Self.entry(2), Self.entry(1)])])
        var (store, d) = await open()
        d.removeTrack("design-track-1")
        XCTAssertEqual(d.items.first?.entries.map(\.track.id), ["design-track-2"])
        await store.close()
        (store, d) = await open()
        XCTAssertEqual(d.items.first?.entries.map(\.track.id), ["design-track-2"], "the same after a relaunch")
        await store.close()
    }

    /// The import commits but index.json can't be deleted: the connection stays, so later changes are written.
    func testChangesLandWhenIndexJsonCantBeDeleted() async throws {
        try writeOldIndex([Self.item(.album, "a1", [Self.entry(1)])])
        try FileManager.default.setAttributes([.posixPermissions: 0o555], ofItemAtPath: folder.path)
        var (store, d) = await open()
        try FileManager.default.setAttributes([.posixPermissions: 0o755], ofItemAtPath: folder.path)
        XCTAssertTrue(FileManager.default.fileExists(atPath: indexJSON.path), "the delete failed")
        XCTAssertEqual(d.items.map(\.id), ["album:a1"])
        d.download(track: Self.track(2), artwork: nil, quality: "original")
        let stats = await store.flush()
        XCTAssertEqual(stats.writes, 1)
        await store.close()

        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), ["track:design-track-2", "album:a1"], "the change landed and nothing is added twice")
        XCTAssertFalse(FileManager.default.fileExists(atPath: indexJSON.path))
        await store.close()
    }

    /// iOS can launch Coral just to run Stop: Stop waits for the saved queue, so nothing is downloaded after it.
    func testStopAtLaunchStopsTheSavedQueue() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        d.download(track: Self.track(2), artwork: nil, quality: "original")
        try write("design-track-2.audio", bytes: 20)
        d.landed("design-track-2", "audio", size: 20)
        await store.close()

        store = DownloadStore(database: database, folder: folder)
        d = Downloads(store: store, folder: folder)
        let stop = try XCTUnwrap(StopDownloadsIntent.stop)
        await stop()
        XCTAssertEqual(d.items.map(\.id), ["track:design-track-2"], "the finished track stays, the waiting one goes")
        await store.close()
        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), ["track:design-track-2"], "the same after a relaunch")
        await store.close()
    }

    /// A track row saved before a field was added still loads; one that can't be read keeps its download's rows.
    func testTrackRowsThatDontDecodeKeepTheirRows() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        d.download(track: Self.track(2), artwork: nil, quality: "original")
        await store.close()

        var old = try XCTUnwrap(JSONSerialization.jsonObject(with: JSONEncoder().encode(Self.track(2))) as? [String: Any])
        old["sortIndex"] = nil; old["genres"] = nil
        do {
            let db = try Database(path: database)
            try db.run("UPDATE download_entry SET track = ? WHERE track_id = ?", .blob(Data("{}".utf8)), .text("design-track-1"))
            try db.run("UPDATE download_entry SET track = ? WHERE track_id = ?", .blob(try JSONSerialization.data(withJSONObject: old)), .text("design-track-2"))
        }

        (store, d) = await open()
        XCTAssertEqual(d.items.map(\.id), ["track:design-track-2"], "the old track row reads; the broken download is left out")
        XCTAssertEqual(d.items.first?.entries.count, 1)
        d.removeTrack("design-track-2")
        await store.close()
        let db = try Database(path: database)
        let left = try db.query("SELECT item_id FROM download_entry") { $0.text(0) ?? "" }
        XCTAssertEqual(left, ["track:design-track-1"], "the broken download's row is still there")
    }

    /// A download planned before the first load ends: the runner waits for the load, so a file already on the phone
    /// is not fetched again.
    func testTheRunnerWaitsForTheLoad() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        try write("design-track-1.flac", bytes: 10)
        d.landed("design-track-1", "flac", size: 10)
        await store.close()

        store = DownloadStore(database: database, folder: folder)
        d = Downloads(store: store, folder: folder)
        // The same track downloaded again at launch, and the server's plan for it (a port with nothing on it).
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        var e = Self.entry(1)
        e.link = "http://127.0.0.1:9/never"
        d.apply(jobId: "job", entries: [e], to: "track:design-track-1")
        d.run()
        await d.ready()
        await d.runnerEnded()
        XCTAssertEqual(d.fetchesStarted, [], "the file on the phone isn't fetched again")
        XCTAssertNotNil(d.local("design-track-1"))
        await store.close()
    }

    /// `-uitest-reset` removes everything at launch, before the first load ends.
    func testRemoveAllBeforeTheLoadEndsKeepsNothing() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        try write("design-track-1.audio", bytes: 10)
        d.landed("design-track-1", "audio", size: 10)
        await store.close()

        store = DownloadStore(database: database, folder: folder)
        d = Downloads(store: store, folder: folder)
        d.removeAll()
        await d.ready()
        await store.close()
        XCTAssertTrue(d.items.isEmpty)
        XCTAssertEqual(d.bytesOnDisk, 0)
        (store, d) = await open()
        XCTAssertTrue(d.items.isEmpty, "the rows are gone too")
        await store.close()
    }

    func testTheFolderIsCheckedOncePerLaunch() async throws {
        var (store, d) = await open()
        d.download(track: Self.track(1), artwork: nil, quality: "original")
        d.download(track: Self.track(2), artwork: nil, quality: "original")
        // A row whose file is gone (a phone restored from a backup), and a file that has no row yet.
        d.landed("design-track-1", "audio", size: 10)
        try write("design-track-2.audio", bytes: 20)
        await store.close()

        (store, d) = await open()
        XCTAssertNil(d.local("design-track-1"), "its file is gone")
        XCTAssertNotNil(d.local("design-track-2"), "its file is there")
        XCTAssertEqual(d.bytesOnDisk, 20)
        await store.close()
    }
}
