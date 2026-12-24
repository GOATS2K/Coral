import XCTest
@testable import Coral

/// Task 389: an `MPV` shuts down (its handle destroyed, its event thread ended) when its owner lets go of it, and a
/// `Player` that goes leaves no mpv behind.
@MainActor
final class MPVShutdownTests: XCTestCase {
    /// Players from earlier tests can still be ending: wait until only the host app's own is left.
    override func setUp() async throws {
        await MPVLeaks.assertBack(to: 1)
    }

    func testAnMPVThatGoesEndsItsThread() async {
        let before = MPV.alive.load(ordering: .relaxed)
        var mpv: MPV? = MPV()
        XCTAssertEqual(MPV.alive.load(ordering: .relaxed), before + 1)
        mpv?.setPause(true)
        mpv = nil
        await MPVLeaks.assertBack(to: before)
    }

    func testAPlayerThatGoesTakesItsMPV() async throws {
        let before = MPV.alive.load(ordering: .relaxed)
        var player: Player? = Player()
        weak let gone = player
        // mpv's first events reach the main queue while the player is still there.
        try await Task.sleep(for: .milliseconds(100))
        player = nil
        XCTAssertNil(gone)
        await MPVLeaks.assertBack(to: before)
    }

    func testManyPlayersLeaveNone() async {
        let before = MPV.alive.load(ordering: .relaxed)
        for _ in 0..<5 { _ = Player() }
        await MPVLeaks.assertBack(to: before)
    }
}

/// The unit tests that make a `Player` check that its mpv is gone when the test ends.
@MainActor
enum MPVLeaks {
    static var alive: Int { MPV.alive.load(ordering: .relaxed) }

    /// Waits for the count of live mpv instances to fall back to `count` (or below: one from an earlier test can end
    /// during this one). That takes a few milliseconds. The 30 s are only the limit for a leak: on a busy CI Mac the
    /// event thread and mpv's own threads can wait seconds for their turn (2 s was too short).
    static func assertBack(to count: Int, file: StaticString = #filePath, line: UInt = #line) async {
        let end = Date().addingTimeInterval(30)
        while alive > count, Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        XCTAssertLessThanOrEqual(alive, count, "mpv instances left behind", file: file, line: line)
    }
}
