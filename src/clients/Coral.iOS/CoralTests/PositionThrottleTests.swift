import XCTest
@testable import Coral

/// Task 384: mpv's `time-pos` is throttled on its event thread. Fake values, no mpv.
final class PositionThrottleTests: XCTestCase {
    /// Runs `values` through the throttle and gives the ones it sends.
    private func sent(_ values: [Double], _ throttle: inout PositionThrottle) -> [Double] {
        values.compactMap { throttle.position($0) }
    }

    private func steady(_ from: Double, _ to: Double, hz: Double = 60) -> [Double] {
        Array(stride(from: from, through: to, by: 1 / hz))
    }

    func testSteadyPlaySendsFourASecond() {
        var t = PositionThrottle()
        let out = sent(steady(10, 20), &t)
        // 10 s at 60 Hz: one value per quarter second, and the first.
        XCTAssertEqual(out.count, 40, accuracy: 1)
        for (a, b) in zip(out, out.dropFirst()) { XCTAssertGreaterThanOrEqual(b - a, PositionThrottle.step - 1e-9) }
    }

    func testBackwardsIsSentAtOnce() {
        var t = PositionThrottle()
        _ = sent(steady(10, 11), &t)
        XCTAssertEqual(t.position(10.95), 10.95)
        XCTAssertEqual(t.position(0), 0)
    }

    func testAfterAResetEveryValueIsSentUntilItMoves() {
        var t = PositionThrottle()
        _ = sent(steady(50, 52), &t)
        t.reset(from: nil)
        // A seek to 20: values stand near 20, then audio flows.
        XCTAssertEqual(sent([20, 20.01, 20.03, 20.05, 20.06], &t), [20, 20.01, 20.03, 20.05, 20.06])
        // 20.06 is 0.05 past the first: the quarter second rule again.
        XCTAssertNil(t.position(20.1))
        XCTAssertEqual(t.position(20.31), 20.31)
    }

    func testAFirstValueBelowTheSeekTargetWaitsForTheTarget() {
        var t = PositionThrottle()
        _ = sent(steady(100, 101), &t)
        // A seek to 30 lands on a keyframe at 29.8. Player waits from 30 (`waitingFrom`).
        t.reset(from: 30)
        XCTAssertEqual(sent([29.8, 29.82, 29.9, 30.0, 30.04], &t), [29.8, 29.82, 29.9, 30.0, 30.04])
        // The first value 0.05 past the target goes out at once, and the wait is over.
        XCTAssertEqual(t.position(30.06), 30.06)
        XCTAssertNil(t.position(30.1))
    }

    func testALaterResetWithoutAStartKeepsTheStart() {
        var t = PositionThrottle()
        // mpv: START_FILE (with Player's start), then FILE_LOADED and PLAYBACK_RESTART (no new start).
        t.reset(from: 60)
        t.reset(from: nil)
        XCTAssertEqual(sent([59.5, 59.9, 60.04], &t), [59.5, 59.9, 60.04])
        XCTAssertEqual(t.position(60.06), 60.06)
        XCTAssertNil(t.position(60.1))
    }

    func testAnOldStartDoesNotHoldTheThrottleOpen() {
        var t = PositionThrottle()
        t.reset(from: 200)
        _ = sent([200, 200.06], &t)
        // Over: a later reset with no start waits from its own first value.
        t.reset(from: nil)
        XCTAssertEqual(sent([10, 10.06], &t), [10, 10.06])
        XCTAssertNil(t.position(10.1))
    }

    func testANewFileDropsAnOldStart() {
        var t = PositionThrottle()
        // A seek to 200 that never got past 200.05: the file ended first.
        t.reset(from: 200)
        _ = sent([199.9, 200.0], &t)
        // mpv starts the appended track; Player gave no start for it.
        t.reset(from: nil, newFile: true)
        XCTAssertEqual(sent([0, 0.06], &t), [0, 0.06])
        XCTAssertNil(t.position(0.1))
    }

    func testANewFileTakesItsOwnStart() {
        var t = PositionThrottle()
        t.reset(from: 200)
        t.reset(from: 30, newFile: true)
        XCTAssertEqual(sent([29.9, 30.0, 30.06], &t), [29.9, 30.0, 30.06])
        XCTAssertNil(t.position(30.1))
    }

    func testAResumeBeforeTheNewFileKeepsTheLoadsStart() {
        var t = PositionThrottle()
        _ = sent(steady(10, 11), &t)
        // TakeOver while paused: mpv reports the resume before START_FILE. The resume gives no start; the new
        // file takes Player's (60).
        t.reset(from: nil)
        t.reset(from: 60, newFile: true)
        XCTAssertEqual(sent([59.6, 59.7, 60.0, 60.04], &t), [59.6, 59.7, 60.0, 60.04])
        XCTAssertEqual(t.position(60.06), 60.06)
        XCTAssertNil(t.position(60.1))
    }

    func testAWaitThatNeverEndsStopsAtItsLimit() {
        var t = PositionThrottle()
        // Under Repeat One a seek near the end loops back to 0 inside the file: the start (275) stays.
        t.reset(from: 275)
        t.reset(from: nil)
        let out = sent(steady(0, 20), &t)
        // The first values go out one by one, then the quarter second rule.
        XCTAssertEqual(Array(out.prefix(PositionThrottle.waitLimit)), Array(steady(0, 20).prefix(PositionThrottle.waitLimit)))
        XCTAssertLessThan(out.count, PositionThrottle.waitLimit + 80)
    }

    func testFlushGivesTheHeldValueOnce() {
        var t = PositionThrottle()
        XCTAssertEqual(t.position(5), 5)
        XCTAssertNil(t.position(5.1))
        XCTAssertNil(t.position(5.2))
        XCTAssertEqual(t.flush(), 5.2)
        XCTAssertNil(t.flush())
        // The quarter second counts from the flushed value.
        XCTAssertNil(t.position(5.4))
        XCTAssertEqual(t.position(5.45), 5.45)
    }

    func testNothingHeldNothingFlushed() {
        var t = PositionThrottle()
        XCTAssertNil(t.flush())
        XCTAssertEqual(t.position(1), 1)
        XCTAssertNil(t.flush())
    }

    /// The values Player gets end `waiting` on the first one 0.05 s past `waitingFrom`.
    @MainActor
    func testPlayerStopsWaitingOnTheFirstValuePastTheTarget() async throws {
        let mpvBefore = MPVLeaks.alive
        do {
            let player = Player()
            try await Task.sleep(for: .milliseconds(200))
            player.autoplay = false
            player.play(tracks: [PlayerNowPlayingTests.track(1)], from: "Test")
            player.handleForTesting(.pause(false))
            player.seek(to: 30)
            var t = PositionThrottle()
            t.reset(from: 30)
            for v in [29.8, 29.82, 29.9, 30.0, 30.04] {
                if let s = t.position(v) { player.handleForTesting(.timePos(s)) }
                XCTAssertTrue(player.waiting, "still waiting at \(v)")
            }
            if let s = t.position(30.06) { player.handleForTesting(.timePos(s)) }
            XCTAssertFalse(player.waiting)
            XCTAssertEqual(player.position, 30.06)
        }
        await MPVLeaks.assertBack(to: mpvBefore)
    }
}
