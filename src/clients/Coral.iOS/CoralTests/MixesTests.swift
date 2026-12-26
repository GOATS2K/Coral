import XCTest
@testable import Coral

/// Mixes against a server that keeps the marks, two rows a page.
@MainActor
final class MixesTests: TracksTestCase {
    private let a = TrackListTests.track("a", "A", album: "X", seconds: 5_000), b = TrackListTests.track("b", "B", album: "X", seconds: 4_000)
    private let c = TrackListTests.track("c", "C", album: "Y", seconds: 3_000), short = TrackListTests.track("s", "S", album: "X", seconds: 1_200)
    private var ids: [String]? { app.mixes.list?.map(\.id) }

    override func setUp() async throws {
        try await super.setUp()
        server.setMixes([a, b, c, short])
        await app.mixes.load()
        XCTAssertEqual(ids, ["a", "b", "c", "s"], "every page")
    }

    func testRemoveTheOthersAndUndoAll() async {
        app.mixes.remove(["a"])
        await eventually("removed") { self.ids == ["b", "c", "s"] }
        XCTAssertEqual(app.nav.mixNotice?.more, ["b", "s"], "the album's others")
        app.mixes.remove(["b", "s"], earlier: ["a"])
        await eventually("the others too") { self.ids == ["c"] }
        let notice = app.nav.mixNotice!
        XCTAssertEqual(notice.removed, ["a", "b", "s"])
        app.mixes.undo(notice)
        XCTAssertNil(app.nav.mixNotice)
        await eventually("all back in their places") { self.ids == ["a", "b", "c", "s"] }
    }

    func testOneNoticeAtATime() async {
        app.mixes.remove(["b"])
        await eventually("removed") { self.app.nav.mixNotice != nil }
        app.mixes.add(b)
        await eventually("added") { self.ids == ["a", "b", "c", "s"] }
        XCTAssertEqual(app.nav.queueNotice?.text, "Added to Mixes")
        XCTAssertNil(app.nav.mixNotice)
        app.mixes.remove(["b"])
        await eventually("removed again") { self.app.nav.mixNotice != nil }
        XCTAssertNil(app.nav.queueNotice)
        app.nav.queueNotice = QueueNotice(text: "Added to queue")
        XCTAssertNil(app.nav.mixNotice)
    }

    func testAnOlderServerHasNoMixes() async {
        for status in [400, 404] {
            server.setMixError(status)
            await app.mixes.load()
            XCTAssertNil(ids, "\(status)")
            XCTAssertNil(app.mixes.has(a))
            server.setMixError(nil)
            await app.mixes.load()
            XCTAssertNotNil(ids)
        }
        server.fail("MixTracks")
        await app.mixes.load()
        XCTAssertNotNil(ids, "a lost connection keeps the list")
    }

    func testARefusedChangeSaysSo() async {
        server.setMixError(500)
        app.mixes.remove(["a"])
        await eventually("the notice") { self.app.nav.queueNotice?.text == "Can’t change Mixes. Try again." }
        XCTAssertEqual(ids?.count, 4)
    }

    func testALateLoadDoesNotBringARemovedMixBack() async {
        server.hold("MixTracks")
        let calls = server.calls.count
        let load = Task { await app.mixes.load() }
        await eventually("asked") { self.server.calls.count > calls }
        app.mixes.remove(["a"])
        await eventually("removed") { self.ids == ["b", "c", "s"] }
        server.release("MixTracks")
        await load.value
        XCTAssertEqual(ids, ["b", "c", "s"])
    }

    func testASignOutDropsALateAnswer() async {
        server.hold("MixTracks")
        let calls = server.calls.count
        let load = Task { await app.mixes.load() }
        await eventually("asked") { self.server.calls.count > calls }
        app.sessionEnded()
        XCTAssertNil(ids)
        server.release("MixTracks")
        await load.value
        XCTAssertNil(ids)
    }

    func testOfflineNothingIsSent() async {
        await goOffline()
        app.mixes.remove(["a"])
        XCTAssertEqual(app.nav.toast?.detail, "You can change Mixes when you’re back online.")
        XCTAssertFalse(server.calls.contains { $0.operation == "MarkMixes" })
        XCTAssertEqual(ids?.count, 4)
    }

    func testWhatTheMenuOffers() {
        XCTAssertEqual(app.mixes.has(short), true, "20 minutes, on the list")
        XCTAssertEqual(app.mixes.has(TrackListTests.track("x", "X", seconds: 901)), false)
        XCTAssertNil(app.mixes.has(TrackListTests.track("y", "Y", seconds: 900)))
    }
}
