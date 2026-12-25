import XCTest
@testable import Coral

/// DownloadLink: transfers start in Coral's own session, move to the background session with the same ids, and the
/// events of moved or cancelled tasks never reach Downloads.
@MainActor
final class DownloadLinkTests: XCTestCase {
    private let url = URL(string: "https://coral.test/l/1")!
    private func tag(_ n: Int) -> DownloadTag { DownloadTag(item: "album:a", track: "t\(n)", container: "flac") }

    /// The next `n` events the link sends.
    private func next(_ events: AsyncStream<DownloadEvent>, _ n: Int) async -> [DownloadEvent] {
        var out: [DownloadEvent] = []
        for await e in events {
            out.append(e)
            if out.count == n { break }
        }
        return out
    }

    private func ids(_ events: [DownloadEvent]) -> [Int] {
        events.map {
            switch $0 {
            case .progress(let id, _, _), .finished(let id, _, _, _), .failed(let id, _, _, _): id
            case .allDelivered: -1
            }
        }
    }

    func testTransfersStartInCoralsSessionAndMoveWithTheirIds() async {
        let app = FakeTransport(), bg = FakeTransport()
        let link = DownloadLink(inApp: app, background: bg)
        let events = link.subscribe()
        let a = link.start(url, tag: tag(1), mobile: false)
        let b = link.start(url, tag: tag(2), mobile: false)
        XCTAssertEqual(app.started.map(\.tag), [tag(1), tag(2)])
        XCTAssertTrue(bg.started.isEmpty)

        link.handOver()
        XCTAssertEqual(Set(app.cancelled), Set(app.started.map(\.id)))
        XCTAssertEqual(Set(bg.started.map(\.tag)), [tag(1), tag(2)])
        XCTAssertEqual(bg.started.map(\.mobile), [false, false], "the mobile data setting goes along")

        // The cancel of a moved task is dropped; the background task's events carry the first id.
        app.emit(.failed(id: app.id(of: "t1")!, tag: tag(1), cancelled: true, message: "cancelled"))
        bg.emit(.finished(id: bg.id(of: "t1")!, tag: tag(1), status: 200, size: 5))
        bg.emit(.progress(id: bg.id(of: "t2")!, tag: tag(2), transfer: Transfer(bytes: 3, speed: 1)))
        let moved = await next(events, 2)
        XCTAssertEqual(ids(moved), [a, b])

        // Started after the hand-over: in the background session.
        _ = link.start(url, tag: tag(3), mobile: true)
        XCTAssertEqual(bg.started.last?.tag, tag(3))
        link.startsInApp = true
        _ = link.start(url, tag: tag(4), mobile: true)
        XCTAssertEqual(app.started.last?.tag, tag(4))
    }

    func testABackgroundTaskFromAnEarlierRunKeepsOneId() async {
        let app = FakeTransport(), bg = FakeTransport()
        bg.tasks = [RunningDownload(id: 7, tag: tag(1), bytes: 10)]
        let link = DownloadLink(inApp: app, background: bg)
        let events = link.subscribe()
        let running = await link.running()
        XCTAssertEqual(running.map(\.tag), [tag(1)])
        bg.emit(.finished(id: 7, tag: tag(1), status: 200, size: 5))
        let landed = await next(events, 1)
        XCTAssertEqual(ids(landed), [running[0].id])
    }

    func testACancelledTransferEndsInItsSessionAndSaysNothing() async {
        let app = FakeTransport(), bg = FakeTransport()
        let link = DownloadLink(inApp: app, background: bg)
        let events = link.subscribe()
        let a = link.start(url, tag: tag(1), mobile: true)
        let b = link.start(url, tag: tag(2), mobile: true)
        link.cancel(a)
        XCTAssertEqual(app.cancelled, [app.id(of: "t1")!])
        app.emit(.failed(id: app.id(of: "t1")!, tag: tag(1), cancelled: true, message: "cancelled"))
        app.emit(.finished(id: app.id(of: "t2")!, tag: tag(2), status: 200, size: 5))
        // Only the background session's "all delivered" counts: it is iOS waiting for Coral.
        app.emit(.allDelivered)
        bg.emit(.allDelivered)
        let got = await next(events, 2)
        XCTAssertEqual(Set(ids(got)), [b, -1], "two sessions: either order")
    }

    /// Task 501: what keeps Coral running, so the transfers can stay in its own session.
    func testWhatKeepsCoralRunning() {
        XCTAssertTrue(DownloadsAwake.keptRunning(playing: true, stuck: false, silence: false), "music, or a track that loads")
        XCTAssertFalse(DownloadsAwake.keptRunning(playing: false, stuck: false, silence: false), "paused, or no track")
        XCTAssertFalse(DownloadsAwake.keptRunning(playing: true, stuck: true, silence: false), "a track that can't start")
        XCTAssertTrue(DownloadsAwake.keptRunning(playing: false, stuck: false, silence: true), "Play on's silence")
    }
}
