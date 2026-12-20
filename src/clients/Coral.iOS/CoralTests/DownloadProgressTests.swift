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
