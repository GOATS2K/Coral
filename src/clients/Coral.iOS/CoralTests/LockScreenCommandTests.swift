import XCTest
@testable import Coral

/// Task 374: each lock screen, Control Center, headphone or CarPlay control sends the playing device a hub command in
/// remote mode, and none while this iPhone plays.
@MainActor
final class LockScreenCommandTests: XCTestCase {
    private func sent(_ command: LockScreenCommand, playing: Bool = true) -> [HubCommand] {
        let h = RemoteFixture.make(playing: playing)
        h.player.lockScreen(command)
        return h.sent.all
    }

    func testEachControlSendsItsCommand() {
        XCTAssertEqual(sent(.play, playing: false).map(\.kind), [.Play])
        XCTAssertEqual(sent(.pause).map(\.kind), [.Pause])
        XCTAssertEqual(sent(.toggle).map(\.kind), [.Pause])
        XCTAssertEqual(sent(.toggle, playing: false).map(\.kind), [.Play])
        XCTAssertEqual(sent(.next).map(\.kind), [.Next])
        XCTAssertEqual(sent(.previous).map(\.kind), [.Previous])
    }

    func testSeekingSendsThePositionInMilliseconds() {
        let commands = sent(.seek(to: 90))
        XCTAssertEqual(commands.map(\.kind), [.Seek])
        XCTAssertEqual(commands.first?.positionMs, 90_000)
    }

    func testPlayingHereSendsNothing() {
        let h = RemoteFixture.make()
        // The other device stopped: the queue stays here, paused.
        h.remote.stateChanged(RemoteFixture.state(revision: 2, active: nil))
        for c: LockScreenCommand in [.pause, .seek(to: 30), .toggle] { h.player.lockScreen(c) }
        XCTAssertTrue(h.sent.all.isEmpty)
    }

    /// Only a command that never reached the hub waits for a reconnect; one the hub refused is not sent again.
    func testOnlyALostConnectionMakesACommandWait() {
        XCTAssertTrue(RemoteControl.lostConnection(HubError(message: "Not connected", lostConnection: true)))
        XCTAssertTrue(RemoteControl.lostConnection(URLError(.networkConnectionLost)))
        XCTAssertFalse(RemoteControl.lostConnection(HubError(message: "No active player.")))
    }
}
