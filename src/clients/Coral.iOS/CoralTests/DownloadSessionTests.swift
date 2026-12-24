import ActivityKit
import XCTest
@testable import Coral

/// A download session in memory: records what Downloads starts and cancels, and sends the events a test gives it.
/// Used on the main actor only.
final class FakeTransport: DownloadTransport, @unchecked Sendable {
    struct Started: Equatable { var id: Int; var tag: DownloadTag; var mobile: Bool }
    var tasks: [RunningDownload] = []
    var started: [Started] = []
    var cancelled: [Int] = []
    var cancelledAll = false
    private var nextId = 100
    private var continuation: AsyncStream<DownloadEvent>.Continuation?
    private var early: [DownloadEvent] = []

    func subscribe() -> AsyncStream<DownloadEvent> {
        let (stream, c) = AsyncStream.makeStream(of: DownloadEvent.self)
        continuation = c
        early.forEach { c.yield($0) }
        early = []
        return stream
    }

    func running() async -> [RunningDownload] { tasks }

    func start(_ url: URL, tag: DownloadTag, mobile: Bool) -> Int {
        nextId += 1
        started.append(Started(id: nextId, tag: tag, mobile: mobile))
        return nextId
    }

    func cancel(_ id: Int) { cancelled.append(id) }
    func cancelAll() { cancelledAll = true; tasks = [] }
    /// Runs while the cancelled tasks end (a file that still lands).
    var ending: (@MainActor () async -> Void)?
    func ended() async { await ending?() }

    /// Sends an event (kept until Downloads subscribes, as the real session keeps them).
    func emit(_ e: DownloadEvent) {
        if let continuation { continuation.yield(e) } else { early.append(e) }
    }

    func id(of track: String) -> Int? { started.last { $0.tag.track == track }?.id }
}

/// Downloads on a background session: a relaunch picks up running tasks and records files that landed while Coral
/// was closed, the events' completion handler waits for the rows, and Stop, expired links, the mobile setting and
/// the idle limit work on the session's tasks.
@MainActor
final class DownloadSessionTests: XCTestCase {
    private typealias Item = Downloads.Item
    private typealias Entry = Downloads.Entry

    private var root: URL!
    private var folder: URL { root.appending(path: "Downloads", directoryHint: .isDirectory) }
    private var database: URL { root.appending(path: "Coral.sqlite") }
    private var clock: TimeInterval = 1_000

    override func setUp() async throws {
        root = FileManager.default.temporaryDirectory.appending(path: "DownloadSessionTests-\(UUID().uuidString)", directoryHint: .isDirectory)
        try FileManager.default.createDirectory(at: folder, withIntermediateDirectories: true)
    }

    override func tearDown() async throws {
        BackgroundEvents.handler = nil
        try? FileManager.default.removeItem(at: root)
    }

    private static func entry(_ n: Int) -> Entry {
        Entry(track: DownloadProgressDesign.track(n), container: "flac", size: Int64(n) * 100, status: "Ready",
              link: "https://coral.test/l/\(n)", error: nil)
    }

    private func tag(_ item: String, _ n: Int) -> DownloadTag {
        DownloadTag(item: item, track: "design-track-\(n)", container: "flac")
    }

    private func open(_ transport: FakeTransport) async -> (DownloadStore, Downloads) {
        let store = DownloadStore(database: database, folder: folder)
        let d = Downloads(store: store, folder: folder, transport: transport)
        d.now = { [unowned self] in clock }
        await d.ready()
        return (store, d)
    }

    /// A planned album download of tracks `ns`, as a job leaves it.
    private func album(_ d: Downloads, _ id: String, _ ns: [Int]) {
        d.download(track: DownloadProgressDesign.track(ns[0]), artwork: nil, quality: "original")
        let itemId = "track:design-track-\(ns[0])"
        d.apply(jobId: "job-\(id)", entries: ns.map(Self.entry), to: itemId)
    }

    /// Runs the runner and waits for it.
    private func run(_ d: Downloads) async {
        d.run()
        await d.runnerEnded()
    }

    /// Waits until every event sent before it is handled: "all events delivered" calls the handler last.
    private func drain(_ t: FakeTransport) async {
        let done = expectation(description: "events handled")
        BackgroundEvents.handler = { done.fulfill() }
        t.emit(.allDelivered)
        await fulfillment(of: [done], timeout: 5)
    }

    private func write(_ name: String, bytes: Int) throws {
        try Data(repeating: 7, count: bytes).write(to: folder.appending(path: name))
    }

    // MARK: Relaunch

    func testTasksRunningAtRelaunchAreNotStartedAgain() async throws {
        var t = FakeTransport()
        var (store, d) = await open(t)
        album(d, "a", [1, 2, 3])
        await run(d)
        XCTAssertEqual(t.started.map(\.tag.track), ["design-track-1", "design-track-2", "design-track-3"])
        await store.close()

        // iOS launches Coral again; the session still runs tracks 1 and 2.
        let old = t.started
        t = FakeTransport()
        t.tasks = old.prefix(2).map { RunningDownload(id: $0.id, tag: $0.tag, bytes: 5) }
        (store, d) = await open(t)
        await run(d)
        XCTAssertEqual(t.started.map(\.tag.track), ["design-track-3"], "only the task that no longer runs starts again")
        XCTAssertEqual(d.downloadingTracks, ["design-track-1", "design-track-2"], "2 run at once; track 3 waits in the session")
        XCTAssertEqual(t.cancelled, [])
        await store.close()
    }

    func testATaskNothingWantsIsCancelledAtRelaunch() async throws {
        let t = FakeTransport()
        t.tasks = [RunningDownload(id: 7, tag: tag("track:gone", 9), bytes: 0)]
        let (store, d) = await open(t)
        XCTAssertEqual(t.cancelled, [7])
        XCTAssertTrue(d.downloadingTracks.isEmpty)
        await store.close()
    }

    /// A file that landed while Coral was closed: its event comes before the load ends, and is recorded once loaded.
    /// The events' completion handler runs after its row is written.
    func testAFileThatLandedWhileClosedIsRecorded() async throws {
        var t = FakeTransport()
        var (store, d) = await open(t)
        album(d, "a", [1, 2])
        await run(d)
        await store.close()

        let ids = t.started.map(\.id)
        t = FakeTransport()
        t.tasks = [RunningDownload(id: ids[1], tag: tag("track:design-track-1", 2), bytes: 0)]
        // The delegate placed the file before Downloads exists.
        try write("design-track-1.flac", bytes: 100)
        t.emit(.finished(id: ids[0], tag: tag("track:design-track-1", 1), status: 200, size: 100))
        let rowWritten = expectation(description: "the row is written before the handler")
        let db = database
        let store2 = DownloadStore(database: database, folder: folder)
        d = Downloads(store: store2, folder: folder, transport: t)
        store = store2
        BackgroundEvents.handler = {
            let rows = (try? Database(path: db).query("SELECT track_id FROM download_file") { $0.text(0) ?? "" }) ?? []
            XCTAssertEqual(rows, ["design-track-1"])
            rowWritten.fulfill()
        }
        t.emit(.allDelivered)
        await fulfillment(of: [rowWritten], timeout: 5)
        XCTAssertNotNil(d.local("design-track-1"))
        XCTAssertEqual(d.bytesOnDisk, 100)
        await run(d)
        XCTAssertEqual(t.started, [], "nothing downloads twice: track 1 is on the phone and track 2 still runs")
        await store.close()

        (store, d) = await open(FakeTransport())
        XCTAssertNotNil(d.local("design-track-1"), "listed after the next launch")
        await store.close()
    }

    /// A file that lands for a download removed meanwhile is deleted.
    func testAFileForARemovedDownloadIsDeleted() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1])
        await run(d)
        let id = try XCTUnwrap(t.id(of: "design-track-1"))
        d.remove(d.items[0])
        XCTAssertEqual(t.cancelled, [id])
        try write("design-track-1.flac", bytes: 10)
        t.emit(.finished(id: id, tag: tag("track:design-track-1", 1), status: 200, size: 10))
        await drain(t)
        _ = await store.flush()
        XCTAssertNil(d.local("design-track-1"))
        XCTAssertFalse(FileManager.default.fileExists(atPath: folder.appending(path: "design-track-1.flac").path))
        await store.close()
    }

    // MARK: Answers

    func testAnExpiredLinkPlansAgainAndAServerErrorFailsTheTrack() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2, 3])
        await run(d)
        let ids = t.started.map(\.id)
        t.emit(.finished(id: ids[0], tag: tag("track:design-track-1", 1), status: 500, size: 0))
        await drain(t)
        XCTAssertEqual(d.items[0].entries[0].error, "HTTP 500")
        XCTAssertEqual(d.items[0].entries[0].status, "Failed")

        // 403: the item's other tasks hold old links too. They go and start again (no server here, so with the
        // same links).
        t.emit(.finished(id: ids[1], tag: tag("track:design-track-1", 2), status: 403, size: 0))
        await drain(t)
        await d.runnerEnded()
        XCTAssertEqual(t.cancelled, [ids[2]])
        XCTAssertEqual(t.started.dropFirst(3).map(\.tag.track), ["design-track-2", "design-track-3"])
        await store.close()
    }

    /// Both running tasks get a 403 when the links expire: the item is planned again once, and the late 403 and
    /// a late 500 from replaced tasks change nothing.
    func testAnswersFromReplacedTasksChangeNothing() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2])
        await run(d)
        let old = t.started.map(\.id)
        t.emit(.finished(id: old[0], tag: tag("track:design-track-1", 1), status: 403, size: 0))
        t.emit(.finished(id: old[1], tag: tag("track:design-track-1", 2), status: 403, size: 0))
        await drain(t)
        await d.runnerEnded()
        XCTAssertEqual(t.cancelled, [old[1]], "the replan cancels the other old task once")
        XCTAssertEqual(t.started.dropFirst(2).map(\.tag.track), ["design-track-1", "design-track-2"], "planned again once")
        let new = t.started.dropFirst(2).map(\.id)
        t.emit(.finished(id: old[1], tag: tag("track:design-track-1", 2), status: 500, size: 0))
        await drain(t)
        XCTAssertEqual(t.cancelled, [old[1]], "the new tasks keep running")
        XCTAssertNil(d.items[0].entries[1].error, "a replaced task's error doesn't fail the track")
        XCTAssertEqual(d.downloadingTracks, Set(["design-track-1", "design-track-2"]))
        XCTAssertEqual(new.count, 2)
        await store.close()
    }

    /// An old task that brings the file after a replan started a new one: the file is kept and the new task goes,
    /// so nothing is downloaded twice.
    func testAFileFromAReplacedTaskEndsTheNewOne() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2])
        await run(d)
        let old = t.started.map(\.id)
        t.emit(.finished(id: old[0], tag: tag("track:design-track-1", 1), status: 403, size: 0))
        await drain(t)
        await d.runnerEnded()
        let newTrack2 = try XCTUnwrap(t.id(of: "design-track-2"))
        XCTAssertNotEqual(newTrack2, old[1])
        try Data(count: 20).write(to: folder.appending(path: "design-track-2.flac"))
        t.emit(.finished(id: old[1], tag: tag("track:design-track-1", 2), status: 200, size: 20))
        await drain(t)
        await d.runnerEnded()
        XCTAssertNotNil(d.local("design-track-2"), "the file is kept")
        XCTAssertTrue(t.cancelled.contains(newTrack2), "the new task for the same file goes")
        XCTAssertFalse(d.downloadingTracks.contains("design-track-2"))
        XCTAssertEqual(t.started.filter { $0.tag.track == "design-track-2" }.count, 2, "not started a third time")
        await store.close()
    }

    func testANetworkErrorMakesTheItemWaitAndACancelChangesNothing() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2])
        await run(d)
        let ids = t.started.map(\.id)
        t.emit(.failed(id: ids[0], tag: tag("track:design-track-1", 1), cancelled: true, message: "cancelled"))
        await drain(t)
        XCTAssertTrue(d.failed.isEmpty)
        t.emit(.failed(id: ids[1], tag: tag("track:design-track-1", 2), cancelled: false, message: "offline"))
        await drain(t)
        XCTAssertEqual(d.failed, ["track:design-track-1"])
        await store.close()
    }

    // MARK: Stop and Cancel

    func testCancelAndStopEndOnlyTheirTasks() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2])
        album(d, "b", [3])
        await run(d)
        let a = d.items.first { $0.id == "track:design-track-1" }!
        d.remove(a)
        XCTAssertEqual(Set(t.cancelled), Set([t.id(of: "design-track-1")!, t.id(of: "design-track-2")!]))
        XCTAssertEqual(d.downloadingTracks, ["design-track-3"])
        d.stopQueue()
        XCTAssertEqual(t.cancelled.last, t.id(of: "design-track-3"))
        XCTAssertTrue(d.downloadingTracks.isEmpty)
        d.removeAll()
        XCTAssertTrue(t.cancelledAll)
        await store.close()
    }

    // MARK: Progress, mobile data and the idle limit

    /// Rows show a ring only for the files the session runs (2 at once), and for one that gets bytes.
    func testOnlyTheRunningFilesAreDownloading() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1, 2, 3, 4])
        await run(d)
        XCTAssertEqual(t.started.count, 4, "the whole album is handed to the session")
        XCTAssertEqual(d.downloadingTracks, ["design-track-1", "design-track-2"])
        clock += 1
        t.emit(.progress(id: t.id(of: "design-track-4")!, tag: tag("track:design-track-1", 4), transfer: Transfer(bytes: 9, speed: 1)))
        await drain(t)
        XCTAssertEqual(d.downloadingTracks, ["design-track-1", "design-track-2", "design-track-4"])
        t.emit(.finished(id: t.id(of: "design-track-1")!, tag: tag("track:design-track-1", 1), status: 200, size: 100))
        await drain(t)
        XCTAssertEqual(d.downloadingTracks, ["design-track-2", "design-track-3", "design-track-4"])
        await store.close()
    }

    func testEachItemGetsOnlyItsOwnBytesInFlight() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1])
        album(d, "b", [2])
        await run(d)
        clock += 1
        t.emit(.progress(id: t.id(of: "design-track-1")!, tag: tag("track:design-track-1", 1), transfer: Transfer(bytes: 40, speed: 10)))
        await drain(t)
        clock += 1
        t.emit(.progress(id: t.id(of: "design-track-2")!, tag: tag("track:design-track-2", 2), transfer: Transfer(bytes: 70, speed: 20)))
        await drain(t)
        let a = d.items.first { $0.id == "track:design-track-1" }!, b = d.items.first { $0.id == "track:design-track-2" }!
        XCTAssertEqual(d.progress(a).bytesDone, 40)
        XCTAssertEqual(d.progress(b).bytesDone, 70)
        XCTAssertEqual(d.transfer?.speed, 30, "the speed of both files")
        XCTAssertTrue(d.isActive(a) && d.isActive(b))
        await store.close()
    }

    func testChangingMobileDataMakesTheTasksAgain() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        d.mobileOverride = false
        album(d, "a", [1, 2])
        await run(d)
        XCTAssertEqual(t.started.map(\.mobile), [false, false])
        let first = t.started.map(\.id)
        d.mobileOverride = true
        d.mobileChanged()
        await d.runnerEnded()
        XCTAssertEqual(Set(t.cancelled), Set(first))
        XCTAssertEqual(t.started.dropFirst(2).map(\.mobile), [true, true])
        await store.close()
    }

    func testNoByteForNinetySecondsFailsTheTransfers() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1])
        await run(d)
        clock += 80
        t.emit(.progress(id: t.id(of: "design-track-1")!, tag: tag("track:design-track-1", 1), transfer: Transfer(bytes: 1, speed: 1)))
        await drain(t)
        clock += 80
        d.checkIdle()
        XCTAssertTrue(t.cancelled.isEmpty, "a byte came 80 s ago")
        clock += 11
        d.checkIdle()
        XCTAssertEqual(t.cancelled, [t.id(of: "design-track-1")!])
        XCTAssertEqual(d.failed, ["track:design-track-1"], "it waits for the server")
        XCTAssertTrue(d.downloadingTracks.isEmpty)
        await store.close()
    }

    /// Coral suspended for minutes while the session downloads: no byte reached Coral, but nothing is cancelled.
    func testComingBackFromSuspensionKeepsTheTransfers() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        album(d, "a", [1])
        await run(d)
        clock += 300
        d.checkIdle(slept: 300)
        XCTAssertTrue(t.cancelled.isEmpty, "the session ran while Coral was suspended")
        XCTAssertTrue(d.failed.isEmpty)
        clock += 89
        d.checkIdle()
        XCTAssertTrue(t.cancelled.isEmpty, "the 90 s count from when Coral came back")
        clock += 2
        d.checkIdle()
        XCTAssertEqual(t.cancelled, [t.id(of: "design-track-1")!])
        await store.close()
    }

    /// On mobile data with downloads on mobile off, iOS holds the tasks: they wait for Wi-Fi and are not cancelled.
    func testWaitingForWiFiIsNoSilentServer() async throws {
        let t = FakeTransport()
        let (store, d) = await open(t)
        d.mobileOverride = false
        d.onMobileOverride = true
        album(d, "a", [1])
        await run(d)
        clock += 600
        d.checkIdle()
        XCTAssertTrue(t.cancelled.isEmpty)
        XCTAssertTrue(d.failed.isEmpty, "it still waits for Wi-Fi")
        XCTAssertTrue(d.downloadingTracks.isEmpty, "iOS holds them: no ring, the rows say Waiting for Wi-Fi")
        XCTAssertFalse(d.isActive(d.items[0]))
        // Wi-Fi again: the 90 s start from now.
        d.onMobileOverride = false
        await run(d)
        XCTAssertEqual(d.downloadingTracks, ["design-track-1"], "on Wi-Fi it downloads again")
        clock += 5
        d.checkIdle()
        XCTAssertTrue(t.cancelled.isEmpty)
        clock += 90
        d.checkIdle()
        XCTAssertEqual(t.cancelled, [t.id(of: "design-track-1")!])
        await store.close()
    }

    // MARK: Files and the Live Activity

    func testThePlaceMovesAFileOnlyOn200() throws {
        let tmp = root.appending(path: "tmp"), dest = folder.appending(path: "x.flac")
        try Data(count: 123).write(to: tmp)
        XCTAssertEqual(try DownloadSession.place(tmp, status: 200, to: dest), 123)
        XCTAssertTrue(FileManager.default.fileExists(atPath: dest.path))
        XCTAssertFalse(FileManager.default.fileExists(atPath: tmp.path))

        try Data(count: 5).write(to: tmp)
        let other = folder.appending(path: "y.flac")
        XCTAssertNil(try DownloadSession.place(tmp, status: 404, to: other))
        XCTAssertFalse(FileManager.default.fileExists(atPath: other.path), "an error body is not kept")
        XCTAssertFalse(FileManager.default.fileExists(atPath: tmp.path))
    }

    func testATagSurvivesTheTaskDescription() {
        let t = DownloadTag(item: "album:1", track: "t", container: "flac")
        XCTAssertEqual(DownloadTag(t.text), t)
        XCTAssertNil(DownloadTag("album:1\nt"))
        XCTAssertNil(DownloadTag(nil))
    }

    /// A stale activity is still updated (and kept at a relaunch); an ended one is not.
    func testAStaleLiveActivityIsUpdatedAndKept() {
        XCTAssertTrue(LiveDownloads.updatable(.active))
        XCTAssertTrue(LiveDownloads.updatable(.stale))
        XCTAssertFalse(LiveDownloads.updatable(.ended))
        XCTAssertFalse(LiveDownloads.updatable(.dismissed))
    }

    /// A wake sends the state even when the numbers didn't change, so the stale date moves on; the loop sends a
    /// change, or the same numbers once a minute.
    func testAWakeSendsTheSameNumbersAgain() {
        let now = Date.now
        var last = DownloadActivityAttributes.ContentState(title: "A", artist: "B", more: 0, done: 1, total: 2, fraction: 0.5,
                                                           speed: 0, secondsLeft: nil, waiting: nil, art: nil, updated: now)
        var state = last
        state.updated = nil
        XCTAssertTrue(LiveDownloads.needsSend(state, last: nil, now: now, resend: false, force: false), "the first one")
        XCTAssertFalse(LiveDownloads.needsSend(state, last: last, now: now.addingTimeInterval(10), resend: true, force: false))
        XCTAssertTrue(LiveDownloads.needsSend(state, last: last, now: now.addingTimeInterval(10), resend: false, force: true), "a wake")
        XCTAssertTrue(LiveDownloads.needsSend(state, last: last, now: now.addingTimeInterval(61), resend: true, force: false), "a minute on")
        last.done = 0
        XCTAssertTrue(LiveDownloads.needsSend(state, last: last, now: now, resend: false, force: false), "new numbers")
    }

    func testTheLiveActivityGoesStaleAfterTwoMinutesAndIsSentAgainEachMinute() {
        XCTAssertEqual(LiveDownloads.staleAfter, 120)
        XCTAssertEqual(LiveDownloads.resendAfter, 60)
        XCTAssertLessThan(LiveDownloads.resendAfter, LiveDownloads.staleAfter, "never stale while Coral runs")
        var a = DownloadActivityAttributes.ContentState(title: "A", artist: "B", more: 0, done: 1, total: 2, fraction: 0.5,
                                                        speed: 0, secondsLeft: nil, waiting: nil, art: nil, updated: .now)
        var b = a
        b.updated = .now.addingTimeInterval(30)
        XCTAssertTrue(LiveDownloads.same(a, b), "only the time differs")
        a.done = 2
        XCTAssertFalse(LiveDownloads.same(a, b))
    }
}
