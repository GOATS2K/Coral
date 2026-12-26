@testable import Coral
import XCTest

final class MixTracklistTests: XCTestCase {
    private let list = MixTracklist(trackId: "mix", tunes: [
        MixTune(start: 0, title: "One"), MixTune(start: 100, title: "Two"),
        MixTune(start: 130, title: "Over Two", over: true), MixTune(start: 200),
    ])

    func testNextGoesFromTuneToTuneAndSkipsTunesPlayedOver() {
        XCTAssertEqual(list.next(from: 0)?.start, 100)
        XCTAssertEqual(list.next(from: 110)?.start, 200)
        XCTAssertNil(list.next(from: 210), "after the last tune the queue moves on")
    }

    func testPreviousRestartsTheTuneThenGoesBack() {
        XCTAssertEqual(list.previous(from: 150, restart: true)?.start, 100)
        XCTAssertEqual(list.previous(from: 102, restart: true)?.start, 0)
        XCTAssertEqual(list.previous(from: 150, restart: false)?.start, 0, "a swipe never restarts")
        XCTAssertNil(list.previous(from: 1, restart: true), "before the first tune the queue moves")
    }

    func testASeekThatLandsALittleEarlyIsTheNewTune() {
        XCTAssertEqual(list.step(at: 99.8), 1)
        XCTAssertEqual(list.next(from: 99.8)?.start, 200)
    }

    func testATuneNobodyKnows() {
        XCTAssertEqual(list.steps.last?.name, "ID - ID")
        XCTAssertEqual(list.steps.last?.unknown, true)
    }
}
