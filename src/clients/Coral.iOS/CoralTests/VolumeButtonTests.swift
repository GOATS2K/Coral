import XCTest
@testable import Coral

/// The volume buttons (task 309): the steps a press makes, who gets the press, and the session.
@MainActor
final class VolumeButtonTests: XCTestCase {
    private let t0 = Date(timeIntervalSinceReferenceDate: 1000)
    private let step = Float(1.0 / 16)

    private func started() -> VolumeButtonLogic {
        var logic = VolumeButtonLogic()
        logic.started(at: t0)
        return logic
    }

    // MARK: Steps and limits (VolumeButtonLogic, the base passed in)

    func testOnePressIsOneStepFromTheBase() {
        var logic = started()
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: 0.5), 0.5625)
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 - step, at: t0 + 2, base: 0.5), 0.4375)
        // The base is the other device's, whatever the iPhone's own volume is.
        XCTAssertEqual(logic.outputChanged(from: 0.25, to: 0.25 + step, at: t0 + 3, base: 0.8) ?? -1, 0.8625, accuracy: 1e-9)
    }

    func testTwoJoinedStepsAreTwoPresses() {
        var logic = started()
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + 2 * step, at: t0 + 1, base: 0.5), 0.625)
    }

    func testAChangeThatIsNoWholeStepIsNoPress() {
        var logic = started()
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.53, at: t0 + 1, base: 0.5))
        XCTAssertNil(logic.outputChanged(from: 0.2, to: 0.6, at: t0 + 2, base: 0.5)) // a jump: a new route's volume
    }

    func testTheOtherDeviceStopsAtItsLimits() {
        var logic = started()
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: 15.5 / 16), 1)
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 - step, at: t0 + 2, base: 0.02), 0)
    }

    func testAShortStepIntoTheIPhonesLimitIsOnePress() {
        var logic = started()
        XCTAssertEqual(logic.outputChanged(from: 0.97, to: 1, at: t0 + 1, base: 0.5), 0.5625)
        XCTAssertEqual(logic.outputChanged(from: 0.03, to: 0, at: t0 + 2, base: 0.5), 0.4375)
    }

    func testNoReportedVolumeSendsNothing() {
        var logic = started()
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: nil))
    }

    // MARK: Who gets the press

    func testWhoGetsThePress() {
        XCTAssertTrue(VolumeButtonLogic.shouldWatch(remoteVolume: 0.5, active: true, otherAudio: false))
        XCTAssertFalse(VolumeButtonLogic.shouldWatch(remoteVolume: nil, active: true, otherAudio: false))
        XCTAssertFalse(VolumeButtonLogic.shouldWatch(remoteVolume: 0.5, active: false, otherAudio: false))
        XCTAssertFalse(VolumeButtonLogic.shouldWatch(remoteVolume: 0.5, active: true, otherAudio: true))
    }

    func testNotStartedIsNoPress() {
        var logic = VolumeButtonLogic()
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0, base: 0.5))
        logic = started()
        logic.ended()
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: 0.5))
    }

    func testTheSessionSettlingIsNoPress() {
        var logic = started()
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 0.1, base: 0.5))
        XCTAssertNotNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 0.4, base: 0.5))
    }

    func testAChangeSoonAfterARouteChangeIsNoPress() {
        var logic = started()
        logic.routeChanged(at: t0 + 10)
        XCTAssertNil(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 10.5, base: 0.5))
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 11.2, base: 0.5), 0.5625)
    }

    func testOnlyANewOutputStartsTheQuietSecond() {
        XCTAssertTrue(VolumeButtonLogic.isNewOutput(.newDeviceAvailable))
        XCTAssertTrue(VolumeButtonLogic.isNewOutput(.oldDeviceUnavailable))
        XCTAssertTrue(VolumeButtonLogic.isNewOutput(.override))
        // Coral's own switch to .ambient when watching starts.
        XCTAssertFalse(VolumeButtonLogic.isNewOutput(.categoryChange))
    }

    func testThePutBackIsNoPress() {
        var logic = started()
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: 0.5), 0.5625)
        logic.putBack(0.5, at: t0 + 1)
        XCTAssertNil(logic.outputChanged(from: 0.5 + step, to: 0.5, at: t0 + 1.05, base: 0.5625))
        // The next real press counts.
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1.2, base: 0.5625), 0.625)
    }

    func testAPressBetweenAPressAndItsPutBackCountsAndThePutBackStillIsNoPress() {
        var logic = started()
        // Held button: press 1, and press 2 comes before press 1's put-back.
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1, base: 0.5), 0.5625)
        logic.putBack(logic.putBackValue(old: 0.5, at: t0 + 1), at: t0 + 1)
        XCTAssertEqual(logic.outputChanged(from: 0.5 + step, to: 0.5 + 2 * step, at: t0 + 1.05, base: 0.5625), 0.625)
        // Press 2 goes back to where the run started too.
        XCTAssertEqual(logic.putBackValue(old: 0.5 + step, at: t0 + 1.05), 0.5)
        logic.putBack(0.5, at: t0 + 1.05)
        // The put-back lands: 0.625 → 0.5 is no press the other way.
        XCTAssertNil(logic.outputChanged(from: 0.5 + 2 * step, to: 0.5, at: t0 + 1.1, base: 0.625))
        // The next real press counts.
        XCTAssertEqual(logic.outputChanged(from: 0.5, to: 0.5 + step, at: t0 + 1.3, base: 0.625), 0.6875)
    }

    func testAPutBackThatNeverCameDoesNotEatALaterPress() {
        var logic = started()
        logic.putBack(0.5, at: t0 + 1)
        XCTAssertEqual(logic.outputChanged(from: 0.5 + step, to: 0.5, at: t0 + 2, base: 0.5625), 0.5)
    }

    // MARK: The session (VolumeKeys with a fake iPhone)

    func testStartingAndEndingTheSession() async {
        let h = Harness.make()
        h.keys.setActive(true)
        await h.keys.settled()
        XCTAssertEqual(h.system.calls, ["activate", "observe"])
        h.keys.setActive(false)
        await h.keys.settled()
        XCTAssertEqual(h.system.calls, ["activate", "observe", "stopObserving", "deactivate"])
        XCTAssertFalse(h.keys.watching)
    }

    func testNoVolumeOrOtherAudioKeepsTheButtonsWithIOS() async {
        let h = Harness.make(supportsVolume: false)
        h.keys.setActive(true)
        await h.keys.settled()
        XCTAssertEqual(h.system.calls, [])

        let other = Harness.make()
        other.system.otherAudio = true
        other.keys.setActive(true)
        await other.keys.settled()
        XCTAssertEqual(other.system.calls, [])
    }

    func testWatchingStartsWhenAnotherAppsAudioStops() async throws {
        let h = Harness.make()
        h.system.otherAudio = true
        h.keys.setActive(true)
        await h.keys.settled()
        XCTAssertFalse(h.keys.watching)
        XCTAssertEqual(h.timer.waits, [.seconds(2)], "no second look is waiting")
        // The other app stops. iOS tells Coral nothing (no session), so Coral looks again by itself.
        h.system.otherAudio = false
        h.timer.fireAll()
        XCTAssertTrue(h.keys.watching)
        XCTAssertEqual(h.timer.waits, [], "it stops looking once it watches")
        await h.keys.settled()
        XCTAssertEqual(h.system.calls, ["activate", "observe"])
    }

    func testTheDeviceStoppingEndsTheWatch() async {
        let h = Harness.make()
        h.keys.setActive(true)
        await h.keys.settled()
        h.remote.stateChanged(Harness.state(revision: 2, active: nil, volume: nil))
        h.keys.update()
        await h.keys.settled()
        XCTAssertEqual(h.system.calls.suffix(2), ["stopObserving", "deactivate"])
    }

    func testPlayingHereEndsTheWatchFirst() async {
        let h = Harness.make()
        let keys = h.keys
        h.player.beforeClaim = { await keys.endNow() }
        keys.setActive(true)
        await keys.settled()
        await h.player.beforeClaim?()
        XCTAssertFalse(keys.watching)
        XCTAssertEqual(h.system.calls.last, "deactivate")
    }

    func testAHaltJustBeforeWatchingCannotEndTheWatchsSession() async {
        let h = Harness.make()
        let keys = h.keys
        h.player.releaseSession = { keys.playerStopped() }
        // Playback moved to the other device: Player halts, then the watch starts at once.
        h.player.halt()
        keys.setActive(true)
        await keys.settled()
        XCTAssertEqual(h.system.calls, ["activate", "observe"])
        XCTAssertTrue(keys.watching)
    }

    func testAHaltWhileNotWatchingEndsPlayersSessionInOrder() async {
        let h = Harness.make(supportsVolume: false)
        let keys = h.keys
        h.player.releaseSession = { keys.playerStopped() }
        h.player.halt()
        await keys.settled()
        XCTAssertEqual(h.system.calls, ["release"])
    }

    func testAPressSendsAndPutsTheIPhoneBack() async {
        let h = Harness.make()
        h.keys.setActive(true)
        await h.keys.settled()
        h.clock.now += 1
        h.system.changed?(0.5, 0.5 + step)
        XCTAssertEqual(h.sent, [0.5625])
        XCTAssertEqual(h.system.putBacks, [0.5])
        // iOS reports the put-back: it is no press.
        h.system.changed?(0.5 + step, 0.5)
        XCTAssertEqual(h.sent, [0.5625])
        XCTAssertTrue(h.remote.volumePanelShown)
    }

    func testAHeldButtonPutsTheIPhoneBackWhereTheRunStarted() async {
        let h = Harness.make()
        h.keys.setActive(true)
        await h.keys.settled()
        h.clock.now += 1
        h.system.changed?(0.5, 0.5 + step)
        h.clock.now += 0.05
        h.system.changed?(0.5 + step, 0.5 + 2 * step) // before the first put-back's change
        h.clock.now += 0.05
        h.system.changed?(0.5 + 2 * step, 0.5) // the put-back lands
        XCTAssertEqual(h.sent, [0.5625, 0.625])
        XCTAssertEqual(h.system.putBacks, [0.5, 0.5])
    }

    func testNoSliderMeansThePublicWay() async {
        let h = Harness.make()
        h.system.canPutBack = false
        h.keys.setActive(true)
        await h.keys.settled()
        h.clock.now += 1
        h.system.changed?(0.5, 0.5 + step)
        h.clock.now += 0.1
        // The iPhone's volume stays where the press took it, and the next press goes on from there.
        h.system.changed?(0.5 + step, 0.5 + 2 * step)
        XCTAssertEqual(h.sent, [0.5625, 0.625])
        XCTAssertEqual(h.system.putBacks, [])
    }
}

/// A RemoteControl that mirrors a device with a volume at 0.5, with VolumeKeys on a fake iPhone.
@MainActor
enum Harness {
    final class Clock { var now = Date(timeIntervalSinceReferenceDate: 1000) }

    struct Parts {
        let remote: RemoteControl
        let player: Player
        let keys: VolumeKeys
        let system: FakeSystemVolume
        let clock: Clock
        let timer: FakeTimer
        let box: SentBox
        var sent: [Double] { box.volumes }
    }

    final class SentBox { var volumes: [Double] = [] }

    static func make(supportsVolume: Bool = true) -> Parts {
        let player = Player(silentOutput: FakeSilentOutput())
        let remote = RemoteControl(player: player)
        // No hold, panel or other-audio check ends by itself: the tests end holds by generation, or fire the timer.
        let timer = FakeTimer()
        remote.volumeTimer = timer.start
        let box = SentBox()
        remote.commandSent = { c in if c.kind == .SetVolume, let v = c.volume { box.volumes.append(v) } }
        remote.devicesChanged([PlaybackDevice(id: "living", name: "Living room", kind: .Desktop, isOnline: true, isActive: true,
                                              canPlay: true, supportsVolume: supportsVolume, lastActiveAt: nil)])
        remote.stateChanged(state(revision: 1, active: "living", volume: 0.5))
        let system = FakeSystemVolume()
        let clock = Clock()
        let keys = VolumeKeys(remote: remote, system: system, now: { clock.now }, timer: timer.start)
        return Parts(remote: remote, player: player, keys: keys, system: system, clock: clock, timer: timer, box: box)
    }

    static func state(revision: Int64, active: String?, volume: Double?) -> HubState {
        HubState(revision: revision, activeDeviceId: active, queueRevision: 0, currentItemId: nil, interlude: nil,
                 isPlaying: true, positionMs: 0, updatedAt: Date(), serverTime: Date(), shuffle: false,
                 unshuffledOrder: nil, repeat: .Off, autoplay: false, volume: volume, context: nil)
    }
}

/// The volume code's timers, ended by the test: each wait is kept until `fireAll` runs it.
@MainActor
final class FakeTimer {
    private var pending: [(duration: Duration, action: @MainActor () -> Void)] = []
    /// The waits that have not run yet, oldest first.
    var waits: [Duration] { pending.map(\.duration) }
    var start: VolumeTimer { { [unowned self] duration, action in self.pending.append((duration, action)) } }

    /// Runs every wait started so far (as if its time had passed). Waits they start stay for the next call.
    func fireAll() {
        let due = pending
        pending = []
        due.forEach { $0.action() }
    }
}

@MainActor
final class FakeSystemVolume: SystemVolume {
    var otherAudio = false
    var canPutBack = true
    private(set) var calls: [String] = []
    private(set) var putBacks: [Float] = []
    private(set) var changed: (@MainActor (Float, Float) -> Void)?

    var otherAudioPlaying: Bool { otherAudio }
    func activate() async { calls.append("activate") }
    func deactivate() async { calls.append("deactivate") }
    func attach() { calls.append("attach") }
    func detach() { calls.append("detach") }
    func release() async { calls.append("release") }
    func observe(_ changed: @escaping @MainActor (Float, Float) -> Void) { calls.append("observe"); self.changed = changed }
    func stopObserving() { calls.append("stopObserving"); changed = nil }
    func putBack(_ value: Float) -> Bool {
        guard canPutBack else { return false }
        putBacks.append(value)
        return true
    }
}
