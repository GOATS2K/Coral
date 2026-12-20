import XCTest
@testable import Coral

/// The dot grid's breath: the same timing as the old TimelineView formula.
final class DotGridTests: XCTestCase {
    /// The formula `DotGrid` used before it moved to Core Animation.
    private func old(_ date: Date) -> Double {
        let t = date.timeIntervalSinceReferenceDate.truncatingRemainder(dividingBy: 60)
        return t < 30 ? t / 30 : 2 - t / 30
    }

    func testProgressMatchesTheOldFormula() {
        let start = Date(timeIntervalSinceReferenceDate: 60 * 1_000_000)
        for s in [0.0, 7.5, 15, 29.9, 30, 45, 59.9, 60, 61] {
            let d = start.addingTimeInterval(s)
            XCTAssertEqual(DotGridPhase.progress(at: d), old(d), accuracy: 1e-9, "at \(s) s")
        }
    }

    func testBreathEnds() {
        XCTAssertEqual(DotGridPhase.scale(0), 1)
        XCTAssertEqual(DotGridPhase.scale(1) * 20, 23, accuracy: 1e-9)
        XCTAssertEqual(DotGridPhase.opacity(0), 0.85, accuracy: 1e-6)
        XCTAssertEqual(DotGridPhase.opacity(1), 0.30, accuracy: 1e-6)
    }

    func testElapsedBeforeTheReferenceDateStaysPositive() {
        let t = DotGridPhase.elapsed(at: Date(timeIntervalSinceReferenceDate: -10))
        XCTAssertEqual(t, 50, accuracy: 1e-9)
    }

    func testReduceMotionRestsAtTwentyPoints() {
        XCTAssertEqual(DotGridPhase.held(phase: nil, reduceMotion: true), 0)
        XCTAssertNil(DotGridPhase.held(phase: nil, reduceMotion: false))
        XCTAssertEqual(DotGridPhase.held(phase: 1, reduceMotion: true), 1, "a preview's fixed phase wins")
    }
}
