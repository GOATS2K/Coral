import XCTest
@testable import Coral

/// Task 501: `paused` before anything plays and while the first track loads. A player that said "playing" with no
/// track made downloads think music kept Coral running, so they stopped when Coral left the screen.
@MainActor
final class PlayerPausedTests: XCTestCase {
    private var mpvBefore = 0

    override func setUp() async throws { mpvBefore = MPVLeaks.alive }
    override func tearDown() async throws { await MPVLeaks.assertBack(to: mpvBefore) }

    private let tracks = [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)]

    /// A new player after mpv's first events (it starts unpaused, and says so on the main queue).
    private func newPlayer() async throws -> Player {
        let player = Player()
        try await Task.sleep(for: .milliseconds(200))
        return player
    }

    func testAPlayerWithNoTrackIsPaused() async throws {
        let player = try await newPlayer()
        XCTAssertNil(player.current)
        XCTAssertTrue(player.paused)
        player.handleForTesting(.pause(false))
        XCTAssertTrue(player.paused, "mpv's own state counts only with a track")
    }

    /// With no server, the link never comes: the track stays loading.
    func testTheFirstPlayShowsAsPlayingWhileItLoads() async throws {
        let player = try await newPlayer()
        player.play(tracks: tracks, from: "Test")
        XCTAssertFalse(player.paused)
        XCTAssertTrue(player.buffering)
        XCTAssertEqual(player.publishedNowPlaying?.playing, true)
        XCTAssertEqual(player.publishedNowPlaying?.rate, 0, "no sound yet")
        XCTAssertEqual(player.nowPlayingWrites, 1)
        try await Task.sleep(for: .milliseconds(200))
        XCTAssertFalse(player.paused)
        XCTAssertTrue(player.buffering)
    }

    func testATakeOverThatStartsPausedStaysPaused() async throws {
        let player = try await newPlayer()
        player.play(tracks: tracks, from: "Test")
        player.load(1, at: 30, play: false)
        XCTAssertTrue(player.paused)
        XCTAssertEqual(player.position, 30)
        XCTAssertEqual(player.publishedNowPlaying?.playing, false)
    }

    /// The hub's state from before the tap: the first play goes on here while its track loads.
    func testAnOlderStateFromAnotherDeviceDoesNotStopTheFirstPlay() async throws {
        let player = try await newPlayer()
        let remote = RemoteControl(player: player)
        remote.devicesChanged([RemoteFixture.studio])
        player.play(tracks: tracks, from: "Test")
        remote.stateChanged(RemoteFixture.state(revision: 1, age: 60))
        XCTAssertFalse(player.isRemote)
        XCTAssertFalse(player.paused)
        XCTAssertEqual(player.current?.track.id, "t1")
        XCTAssertNil(remote.playingOn)
    }

    func testAPlayerThatSignedOutStaysPaused() async throws {
        let player = try await newPlayer()
        player.play(tracks: tracks, from: "Test")
        player.signedOut()
        player.handleForTesting(.pause(false))
        XCTAssertNil(player.current)
        XCTAssertTrue(player.paused)
    }
}
