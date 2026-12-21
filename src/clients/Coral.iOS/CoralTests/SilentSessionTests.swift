import XCTest
@testable import Coral

/// Task 374: when Coral holds the silent session that keeps it the Now Playing app while another device plays.
@MainActor
final class SilentSessionTests: XCTestCase {
    private let t0 = Date(timeIntervalSinceReferenceDate: 1000)

    private func hold(remote: Bool = true, playing: Bool = true, pausedAt: Date? = nil, holding: Bool = false,
                      otherAudio: Bool = false, interrupted: Bool = false, now: Date? = nil) -> Bool {
        SilentSessionRule.shouldHold(remote: remote, playing: playing, pausedAt: pausedAt, holding: holding,
                                     otherAudio: otherAudio, interrupted: interrupted, now: now ?? t0)
    }

    // MARK: The rule

    func testHoldsWhileAnotherDevicePlays() {
        XCTAssertTrue(hold())
        XCTAssertFalse(hold(remote: false))
    }

    func testAnotherAppsAudioStopsAStartButNotAHold() {
        XCTAssertFalse(hold(otherAudio: true))
        XCTAssertTrue(hold(holding: true, otherAudio: true))
    }

    func testAnInterruptionEndsIt() {
        XCTAssertFalse(hold(interrupted: true))
        XCTAssertFalse(hold(holding: true, interrupted: true))
    }

    func testItStaysFiveMinutesAfterAPause() {
        XCTAssertTrue(hold(playing: false, pausedAt: t0, holding: true, now: t0 + 299))
        XCTAssertFalse(hold(playing: false, pausedAt: t0, holding: true, now: t0 + 300))
        XCTAssertFalse(hold(playing: false, pausedAt: nil))
    }

    /// Opening Coral a minute after the other device paused: nothing plays, so no silence starts.
    func testAPauseNeverStartsIt() {
        XCTAssertFalse(hold(playing: false, pausedAt: t0, holding: false, now: t0 + 60))
    }

    func testAHubDropOnlyKeepsASilenceThatHolds() {
        XCTAssertTrue(SilentSessionRule.shouldHold(remote: false, playing: false, pausedAt: nil, holding: true,
                                                   otherAudio: false, interrupted: false, reconnecting: true, now: t0))
        XCTAssertFalse(SilentSessionRule.shouldHold(remote: false, playing: false, pausedAt: nil, holding: false,
                                                    otherAudio: false, interrupted: false, reconnecting: true, now: t0))
        XCTAssertFalse(SilentSessionRule.shouldHold(remote: false, playing: false, pausedAt: nil, holding: true,
                                                    otherAudio: false, interrupted: false, reconnecting: false, now: t0))
    }

    // MARK: RemoteControl and the session

    func testAnotherDevicePlayingStartsTheSilence() async {
        let h = RemoteFixture.make()
        await h.player.silence.settled()
        XCTAssertTrue(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start"])
    }

    func testAnotherAppPlayingKeepsItOff() async {
        let h = RemoteFixture.make(otherAudio: true)
        await h.player.silence.settled()
        XCTAssertFalse(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, [])
    }

    func testItStopsFiveMinutesAfterTheOtherDevicePaused() async {
        let h = RemoteFixture.make()
        var clock = Date()
        h.remote.now = { clock }
        h.remote.stateChanged(RemoteFixture.state(revision: 2, playing: false, serverTime: clock))
        XCTAssertTrue(h.player.silence.holding)
        clock += 301
        h.remote.updateSilence()
        await h.player.silence.settled()
        XCTAssertFalse(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start", "stop"])
        // Playing again starts it again.
        h.remote.stateChanged(RemoteFixture.state(revision: 3, playing: true, serverTime: clock))
        await h.player.silence.settled()
        XCTAssertEqual(h.output.calls, ["start", "stop", "start"])
    }

    func testANewRemoteSessionStartsItsOwnPauseClock() async {
        let h = RemoteFixture.make()
        var clock = Date()
        h.remote.now = { clock }
        h.remote.stateChanged(RemoteFixture.state(revision: 2, playing: false, serverTime: clock))
        // The other device stops; much later it plays again and pauses: the old pause (10 minutes ago) doesn't end
        // the silence, the new one counts.
        h.remote.stateChanged(RemoteFixture.state(revision: 3, active: nil, playing: false, serverTime: clock))
        clock += 600
        h.remote.stateChanged(RemoteFixture.state(revision: 4, playing: true, serverTime: clock))
        await h.player.silence.settled()
        h.remote.stateChanged(RemoteFixture.state(revision: 5, playing: false, age: 1, serverTime: clock))
        await h.player.silence.settled()
        XCTAssertTrue(h.player.isRemote)
        XCTAssertTrue(h.player.silence.holding)
    }

    func testACallStopsItAndItsEndStartsItAgain() async {
        let h = RemoteFixture.make()
        h.player.silence.interruptionBegan()
        XCTAssertFalse(h.player.silence.holding)
        // Hub updates during the call change nothing.
        h.remote.stateChanged(RemoteFixture.state(revision: 2, positionMs: 70_000))
        XCTAssertFalse(h.player.silence.holding)
        h.player.silence.interruptionEnded(resume: true)
        await h.player.silence.settled()
        XCTAssertTrue(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start", "stop", "start"])
    }

    func testAnotherAppTakingOverKeepsItOffUntilCoralIsOpenAgain() async {
        let h = RemoteFixture.make()
        h.player.silence.interruptionBegan()
        h.player.silence.interruptionEnded(resume: false)
        h.remote.stateChanged(RemoteFixture.state(revision: 2, positionMs: 70_000))
        XCTAssertFalse(h.player.silence.holding)
        h.remote.foreground()
        await h.player.silence.settled()
        XCTAssertTrue(h.player.silence.holding)
    }

    func testRemoteModeEndingStopsIt() async {
        let h = RemoteFixture.make()
        h.remote.stateChanged(RemoteFixture.state(revision: 2, active: nil))
        await h.player.silence.settled()
        XCTAssertFalse(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start", "stop"])
    }

    func testAHubDropKeepsItForAMinute() async {
        let h = RemoteFixture.make()
        var clock = Date()
        h.remote.now = { clock }
        h.remote.hubDroppedForTesting()
        XCTAssertFalse(h.player.isRemote)
        XCTAssertTrue(h.player.silence.holding)
        clock += 61
        h.remote.updateSilence()
        await h.player.silence.settled()
        XCTAssertFalse(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start", "stop"])
    }

    func testTheHubBackInTimeKeepsItWithoutABreak() async {
        let h = RemoteFixture.make()
        var clock = Date()
        h.remote.now = { clock }
        h.remote.hubDroppedForTesting()
        clock += 5
        // Back on the hub: the other device still plays.
        h.remote.stateChanged(RemoteFixture.state(revision: 2, serverTime: clock))
        XCTAssertTrue(h.player.isRemote)
        clock += 120
        h.remote.updateSilence()
        await h.player.silence.settled()
        XCTAssertTrue(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start"])
    }

    func testACallAfterAHubDropStopsItAndTheHubComingBackStartsItAfterTheCall() async {
        let h = RemoteFixture.make()
        var clock = Date()
        h.remote.now = { clock }
        h.remote.hubDroppedForTesting()
        XCTAssertFalse(h.player.isRemote)
        XCTAssertTrue(h.player.silence.holding)
        // A call: the silence lets go (iOS stopped the engine), and this iPhone's paused queue stays paused.
        h.player.interruption(began: true, resume: false)
        XCTAssertFalse(h.player.silence.holding)
        XCTAssertTrue(h.player.silence.interrupted)
        // The hub is back during the call: nothing starts.
        clock += 5
        h.remote.stateChanged(RemoteFixture.state(revision: 2, serverTime: clock))
        XCTAssertFalse(h.player.silence.holding)
        // The call ends: the silence starts again.
        h.player.interruption(began: false, resume: true)
        await h.player.silence.settled()
        XCTAssertTrue(h.player.silence.holding)
        XCTAssertEqual(h.output.calls, ["start", "stop", "start"])
    }

    func testAFailedStartLetsGo() async {
        let output = FakeSilentOutput()
        output.startWorks = false
        let silence = SilentSession(output: output)
        silence.set(true)
        XCTAssertTrue(silence.holding)
        await silence.settled()
        XCTAssertFalse(silence.holding)
        // The next hub update tries again.
        output.startWorks = true
        silence.set(true)
        await silence.settled()
        XCTAssertTrue(silence.holding)
        XCTAssertEqual(output.calls, ["start failed", "start"])
    }

    func testSigningOutStopsIt() async {
        let h = RemoteFixture.make()
        h.remote.disconnect()
        await h.player.silence.settled()
        XCTAssertEqual(h.output.calls, ["start", "stop"])
    }
}

/// The real silence on the simulator: a new output (AirPods, CarPlay) stops the engine, and it must start again.
/// CI's simulator has no sound device: there the start must fail cleanly (no crash) and the restart tests skip.
@MainActor
final class AudioEngineSilenceTests: XCTestCase {
    /// Starts the silence, or skips when this machine has no audio output.
    private func started() async throws -> AudioEngineSilence {
        let silence = AudioEngineSilence()
        let ok = await silence.start()
        XCTAssertEqual(ok, silence.engineForTesting != nil)
        if !ok { throw XCTSkip("No audio output on this machine: the silence can't play here.") }
        return silence
    }

    func testAStartWithNoOutputFailsWithoutACrash() async {
        let silence = AudioEngineSilence()
        let ok = await silence.start()
        // With an output it plays; without one (CI) it reports the failure and holds nothing.
        XCTAssertEqual(ok, silence.engineForTesting?.isRunning == true)
        await silence.stop()
        XCTAssertNil(silence.engineForTesting)
    }

    func testAConfigurationChangeStartsTheSilenceAgain() async throws {
        let silence = try await started()
        let first = try XCTUnwrap(silence.engineForTesting)
        // What iOS does on a route change: the engine stops and posts the change.
        first.stop()
        NotificationCenter.default.post(name: .AVAudioEngineConfigurationChange, object: first)
        // The observer runs on the main queue: give it a turn.
        for _ in 0..<40 where silence.engineForTesting === first { try await Task.sleep(for: .milliseconds(50)) }
        let next = try XCTUnwrap(silence.engineForTesting)
        XCTAssertFalse(next === first)
        XCTAssertTrue(next.isRunning)
        await silence.stop()
    }

    func testAChangeAfterTheStopDoesNothing() async throws {
        let silence = try await started()
        let first = try XCTUnwrap(silence.engineForTesting)
        await silence.stop()
        NotificationCenter.default.post(name: .AVAudioEngineConfigurationChange, object: first)
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertNil(silence.engineForTesting)
    }
}
