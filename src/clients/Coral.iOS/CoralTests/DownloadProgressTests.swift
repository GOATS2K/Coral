import XCTest
@testable import Coral

/// DownloadProgressThrottle: what reaches the main actor while a file comes in.
final class DownloadProgressThrottleTests: XCTestCase {
    func testTheFirstCountPasses() {
        let t = DownloadProgressThrottle(started: 100)
        XCTAssertEqual(t.take(16_384, at: 100.01)?.bytes, 16_384)
    }

    func testCountsWithinTheIntervalAreDropped() {
        let t = DownloadProgressThrottle(started: 0)
        XCTAssertNotNil(t.take(1_000, at: 1.0))
        XCTAssertNil(t.take(2_000, at: 1.1))
        XCTAssertNil(t.take(3_000, at: 1.24))
        XCTAssertEqual(t.take(4_000, at: 1.25)?.bytes, 4_000, "the next count after 0.25 s passes")
    }

    func testTheSameCountIsDropped() {
        let t = DownloadProgressThrottle(started: 0)
        XCTAssertNotNil(t.take(1_000, at: 1.0))
        XCTAssertNil(t.take(1_000, at: 2.0))
    }

    func testAThousandChunksInTwoSecondsGiveAtMostNineValues() {
        let t = DownloadProgressThrottle(started: 0)
        let passed = (1...1_000).compactMap { t.take(Int64($0) * 16_384, at: Double($0) * 0.002) }
        XCTAssertLessThanOrEqual(passed.count, 9)
        XCTAssertGreaterThanOrEqual(passed.count, 7)
    }

    func testTheSpeedWaitsHalfASecond() {
        let t = DownloadProgressThrottle(started: 10)
        XCTAssertEqual(t.take(1_000_000, at: 10.4)?.speed, 0)
        XCTAssertEqual(t.take(4_000_000, at: 12)?.speed, 2_000_000)
    }

    func testCallsFromManyThreads() {
        let t = DownloadProgressThrottle(started: 0)
        DispatchQueue.concurrentPerform(iterations: 1_000) { n in _ = t.take(Int64(n + 1), at: Double(n) * 0.001) }
        XCTAssertNotNil(t.take(5_000, at: 10))
    }
}

/// counts(_:) and progress(_:) agree, and only the downloading item gets the bytes in flight.
@MainActor
final class DownloadCountsTests: XCTestCase {
    func testCountsMatchProgress() {
        let c = DownloadProgressDesign.cases[0]
        let d = DownloadProgressDesign.app(c).downloads
        let i = d.items[0]
        let counts = d.counts(i), p = d.progress(i)
        XCTAssertEqual(counts, Downloads.Counts(done: p.done, total: p.total, preparing: p.preparing, failed: p.failed))
        XCTAssertEqual(counts.done, 3)
        XCTAssertFalse(counts.complete)
        XCTAssertEqual(p.bytesDone, 3 * 30_000_000 + 4_200_000, "files on the phone and the bytes in flight")
        XCTAssertTrue(d.isActive(i))
        XCTAssertEqual(d.transfer?.speed, 4_200_000)
    }

    func testOtherItemsGetNoBytesInFlight() {
        let d = DownloadProgressDesign.app(DownloadProgressDesign.cases[0]).downloads
        let downloading = d.items[0]
        var other = downloading
        other.scopeId = "other"
        other.entries = [Downloads.Entry(track: DownloadProgressDesign.track(99), container: "flac", size: 1_000, status: "Ready")]
        d.design(items: [downloading, other], onDisk: [], downloading: downloading.entries[0].track.id,
                 transfer: Transfer(bytes: 500, speed: 1))
        XCTAssertEqual(d.progress(other).bytesDone, 0)
        XCTAssertFalse(d.isActive(other))
        XCTAssertEqual(d.progress(downloading).bytesDone, 500)
    }
}

/// The queue, counts and lists come from one summary per change, with the same answers as the old walk per call.
@MainActor
final class DownloadSummaryTests: XCTestCase {
    private typealias Item = Downloads.Item
    private typealias Entry = Downloads.Entry

    private static func entry(_ n: Int, container: String? = "flac", status: String = "Ready", error: String? = nil) -> Entry {
        Entry(track: DownloadProgressDesign.track(n), container: container, size: Int64(n) * 1_000, status: status, link: "l", error: error)
    }

    private static func item(_ id: String, jobId: String? = "job", _ entries: [Entry]) -> Item {
        Item(scope: .album, scopeId: id, title: id, kind: "Album", artistLine: "", artwork: nil, quality: "original",
             jobId: jobId, entries: entries, added: .now)
    }

    /// Newest first, as in the app: every case the queue and the counts tell apart.
    private static let mixed: [Item] = [
        item("no-job", jobId: nil, [entry(1)]),
        item("finished", [entry(2), entry(3)]),
        item("half", [entry(4), entry(5), entry(6, status: "Transcoding"), entry(7, status: "Queued")]),
        item("failed", [entry(8, status: "Failed"), entry(9, status: "Unavailable"), entry(10, error: "HTTP 500")]),
        // Track 4 again at another quality: its file on the phone is the flac one.
        item("other-quality", [entry(4, container: "m4a"), entry(11, container: nil)]),
    ]
    private static let files: Set<String> = ["design-track-2", "design-track-3", "design-track-4", "design-track-11"]

    private func downloads(_ items: [Item]? = nil, downloading: String? = nil, bytes: Int64 = 0) -> Downloads {
        let d = Downloads()
        d.design(items: items ?? Self.mixed, onDisk: Self.files, downloading: downloading, transfer: Transfer(bytes: bytes, speed: 1))
        return d
    }

    // The old walks, per call.
    private func oldOnDisk(_ d: Downloads, _ e: Entry) -> Bool { d.local(e.track.id) == Downloads.file(e) }
    private func oldCounts(_ d: Downloads, _ i: Item) -> Downloads.Counts {
        var c = Downloads.Counts(total: i.entries.count)
        for e in i.entries {
            if oldOnDisk(d, e) { c.done += 1; continue }
            switch e.status {
            case "Failed", "Unavailable": c.failed += 1
            case "Queued", "Transcoding": c.preparing += 1
            default: break
            }
        }
        return c
    }

    func testIsOnDiskMatchesTheFileCheck() {
        let d = downloads()
        for i in Self.mixed { for e in i.entries { XCTAssertEqual(d.isOnDisk(e), oldOnDisk(d, e), "\(i.id) \(e.track.id)") } }
        XCTAssertTrue(d.isOnDisk(Self.mixed[2].entries[0]), "flac on the phone")
        XCTAssertFalse(d.isOnDisk(Self.mixed[4].entries[0]), "the same track at another quality")
        XCTAssertTrue(d.isOnDisk(Self.mixed[4].entries[1]), "no container: .audio")
    }

    func testQueueKeepsOrderAndFilters() {
        let d = downloads()
        let old = Self.mixed.reversed().filter { i in
            i.jobId == nil || i.entries.contains { !oldOnDisk(d, $0) && $0.status != "Failed" && $0.status != "Unavailable" && $0.error == nil }
        }
        XCTAssertEqual(d.queue.map(\.id), old.map(\.id))
        XCTAssertEqual(d.queue.map(\.scopeId), ["other-quality", "half", "no-job"])
    }

    func testCountsListsAndSizesMatchTheOldWalk() {
        let d = downloads()
        for i in Self.mixed {
            XCTAssertEqual(d.counts(i), oldCounts(d, i), i.id)
            XCTAssertEqual(d.size(i), i.entries.reduce(0) { $0 + ($1.size ?? 0) }, i.id)
            let p = d.progress(i)
            XCTAssertEqual(p.bytesDone, i.entries.filter { oldOnDisk(d, $0) }.reduce(0) { $0 + ($1.size ?? 0) }, i.id)
        }
        XCTAssertEqual(d.downloading.map(\.scopeId), Self.mixed.filter { !oldCounts(d, $0).complete }.map(\.scopeId))
        XCTAssertEqual(d.done.map(\.scopeId), ["finished"])
        XCTAssertEqual(d.counts(Self.mixed[2]), Downloads.Counts(done: 1, total: 4, preparing: 2, failed: 0))
        XCTAssertEqual(d.counts(Self.mixed[3]), Downloads.Counts(done: 0, total: 3, preparing: 0, failed: 2))
    }

    func testBytesInFlightGoToTheActiveItemOnly() {
        let d = downloads(downloading: "design-track-5", bytes: 700)
        XCTAssertTrue(d.isActive(Self.mixed[2]))
        XCTAssertFalse(d.isActive(Self.mixed[4]))
        XCTAssertEqual(d.progress(Self.mixed[2]).bytesDone, 4_000 + 700)
        XCTAssertEqual(d.progress(Self.mixed[4]).bytesDone, 11_000)
    }

    func testAnItemOutsideTheDownloadsIsWorkedOut() {
        let d = downloads()
        let gone = Self.item("gone", [Self.entry(2), Self.entry(12)])
        XCTAssertEqual(d.counts(gone), Downloads.Counts(done: 1, total: 2, preparing: 0, failed: 0))
    }

    func testTheSummaryIsBuiltOncePerChange() {
        let d = downloads(downloading: "design-track-5", bytes: 1)
        let half = Self.mixed[2]
        for _ in 0..<1_000 {
            if let cur = d.queue.first { _ = d.progress(cur); _ = d.isActive(cur) }
            _ = d.counts(Self.mixed[1]); _ = d.downloading; _ = d.done; _ = d.isOnDisk(half.entries[0])
        }
        XCTAssertEqual(d.cacheBuilds, 1, "1,000 reads, one build")

        // A file landing (onDisk's didSet) clears it.
        d.designLand("design-track-5")
        XCTAssertEqual(d.counts(half).done, 2, "the landed file counts")
        XCTAssertEqual(d.progress(half).bytesDone, 4_000 + 5_000 + 1)
        _ = d.queue; _ = d.isActive(half)
        XCTAssertEqual(d.cacheBuilds, 2, "one build after a file lands")

        // A change to the items (items' didSet) clears it.
        d.design(items: Array(Self.mixed.dropFirst()), onDisk: Self.files, downloading: nil, transfer: nil)
        XCTAssertEqual(d.queue.map(\.scopeId), ["other-quality", "half"], "the removed item is gone")
        _ = d.counts(half); _ = d.downloading
        XCTAssertEqual(d.cacheBuilds, 3, "one build after the items change")
    }

    /// What the pill does per redraw (1,000 times), against 28,760 tracks in 20 downloads, half on the phone.
    func testPillReadsAgainstALargeLibrary() {
        let per = 1_438
        let items = (0..<20).map { k in Self.item("big\(k)", (0..<per).map { Self.entry(k * per + $0) }) }
        let files = Set((0..<(20 * per)).filter { $0 % 2 == 0 }.map { "design-track-\($0)" })
        let d = Downloads()
        d.design(items: items, onDisk: files, downloading: "design-track-1", transfer: Transfer(bytes: 1, speed: 1))
        measure {
            for _ in 0..<1_000 {
                if let cur = d.queue.first, d.isActive(cur) { _ = d.progress(cur) }
            }
        }
    }
}
