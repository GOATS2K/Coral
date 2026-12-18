import SwiftUI
import XCTest
@testable import Coral

/// #306's hold is the only one (task 309): a volume button press, the volume panel's slider and Play on's row all
/// hold in RemoteControl, so they show the same value. The panel and Play on's row both draw `remote.shownVolume`
/// and send their changes through `remote.changeVolume`. Holds end by generation, as in VolumeHoldTests: no clock.
@MainActor
final class SharedVolumeHoldTests: XCTestCase {
    private let step = Float(1.0 / 16)

    private func watching() async -> Harness.Parts {
        let h = Harness.make()
        h.keys.setActive(true)
        await h.keys.settled()
        h.clock.now += 1
        return h
    }

    /// A press from the iPhone at `from` (no put-back in these tests, so each press starts where the last ended).
    private func press(_ h: Harness.Parts, from: Float, up: Bool = true) {
        h.system.changed?(from, up ? from + step : from - step)
        h.clock.now += 0.6
    }

    func testOneValueForThePressThePanelAndPlayOn() async {
        let h = await watching()
        h.system.canPutBack = false
        press(h, from: 0.25)
        XCTAssertEqual(h.remote.volumeHold.value, 0.5625)
        XCTAssertEqual(h.remote.shownVolume, 0.5625) // what the panel and Play on's row draw
        XCTAssertTrue(h.remote.volumePanelShown)
    }

    func testALateReportDoesNotMoveTheHeldValue() async {
        let h = await watching()
        h.system.canPutBack = false
        press(h, from: 0.25)
        h.remote.stateChanged(Harness.state(revision: 2, active: "living", volume: 0.5))
        XCTAssertEqual(h.remote.shownVolume, 0.5625)
    }

    func testQuickPressesAddUpAndALateReportDoesNotUndoThem() async {
        let h = await watching()
        h.system.canPutBack = false
        press(h, from: 0.25)
        press(h, from: 0.25 + step)
        press(h, from: 0.25 + 2 * step)
        XCTAssertEqual(h.sent, [0.5625, 0.625, 0.6875])
        h.remote.stateChanged(Harness.state(revision: 2, active: "living", volume: 0.5625))
        XCTAssertEqual(h.remote.shownVolume, 0.6875)
    }

    func testAPressGoesOnFromADragOnPlayOnsRow() async {
        let h = await watching()
        h.system.canPutBack = false
        press(h, from: 0.25)
        let first = h.remote.volumeHold.generation
        // Play on's row: drag steps hold without sending, the release sends.
        h.remote.changeVolume(0.7, send: false)
        h.remote.changeVolume(0.75, send: true)
        h.remote.endVolumeHold(first) // the first press's wait ends: the drag's hold stays
        XCTAssertEqual(h.remote.shownVolume, 0.75)
        press(h, from: 0.25 + step)
        XCTAssertEqual(h.sent, [0.5625, 0.75, 0.8125])
    }

    func testTheEndShowsTheLatestReport() async {
        let h = await watching()
        h.system.canPutBack = false
        press(h, from: 0.25)
        press(h, from: 0.25 + step)
        h.remote.stateChanged(Harness.state(revision: 2, active: "living", volume: 0.5625))
        h.remote.endVolumeHold(h.remote.volumeHold.generation)
        XCTAssertEqual(h.remote.shownVolume, 0.5625)
        h.remote.stateChanged(Harness.state(revision: 3, active: "living", volume: 0.3))
        XCTAssertEqual(h.remote.shownVolume, 0.3)
    }

    func testAnotherDeviceEndsTheHoldAndThePanel() async {
        let h = await watching()
        press(h, from: 0.25)
        h.remote.stateChanged(Harness.state(revision: 2, active: nil, volume: nil))
        XCTAssertNil(h.remote.volumeHold.value)
        XCTAssertFalse(h.remote.volumePanelShown)
    }

    func testATouchKeepsThePanelAndItGoesAfterTheFingerLifts() async throws {
        let h = await watching()
        h.remote.panelDuration = .milliseconds(50)
        press(h, from: 0.25)
        h.remote.holdVolumePanel(.touch, true) // a finger rests on the knob: no change is sent
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertTrue(h.remote.volumePanelShown, "the panel went under the finger")
        h.remote.holdVolumePanel(.touch, false)
        XCTAssertTrue(h.remote.volumePanelShown)
        for _ in 0..<100 where h.remote.volumePanelShown { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertFalse(h.remote.volumePanelShown, "the panel stayed after the finger lifted")
    }

    func testVoiceOverAndATouchBothKeepThePanel() async throws {
        let h = await watching()
        h.remote.panelDuration = .milliseconds(50)
        press(h, from: 0.25)
        h.remote.holdVolumePanel(.voiceOver, true)
        h.remote.holdVolumePanel(.touch, true)
        h.remote.holdVolumePanel(.touch, false)
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertTrue(h.remote.volumePanelShown, "VoiceOver is still on the slider")
    }

    func testTheSliderKeepsNoHoldOfItsOwn() {
        XCTAssertEqual(VolumeHold.duration, .seconds(1))
        let slider = VolumeSlider(value: 0.5, track: .gray, fill: .white) { _, _ in }
        let holds = Mirror(reflecting: slider).children.filter { child in
            String(describing: type(of: child.value)).contains("VolumeHold")
        }
        XCTAssertTrue(holds.isEmpty, "VolumeSlider holds a value of its own: \(holds.map(\.label))")
    }
}
