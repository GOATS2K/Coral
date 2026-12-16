import XCTest
@testable import Coral

/// Play on's volume slider (task 306): only the last change's wait ends the hold.
final class VolumeHoldTests: XCTestCase {
    func testAHeldValueShowsUntilItsWaitEnds() {
        var hold = VolumeHold()
        XCTAssertNil(hold.value)
        let g = hold.set(0.9)
        XCTAssertEqual(hold.value, 0.9)
        hold.end(g)
        XCTAssertNil(hold.value)
    }

    func testAnEarlierWaitDoesNotEndALaterChange() {
        var hold = VolumeHold()
        let first = hold.set(0.3)
        hold.set(0.4) // a second drag
        hold.end(first)
        XCTAssertEqual(hold.value, 0.4)
        let last = hold.set(0.5)
        hold.end(last)
        XCTAssertNil(hold.value)
    }

    func testAVoiceOverStepHoldsLikeADrag() {
        var hold = VolumeHold()
        let drag = hold.set(0.2)
        let step = hold.set(0.3)
        hold.end(drag)
        XCTAssertEqual(hold.value, 0.3)
        hold.end(step)
        XCTAssertNil(hold.value)
    }
}
