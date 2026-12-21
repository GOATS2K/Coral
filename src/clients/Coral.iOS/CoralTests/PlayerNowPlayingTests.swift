import MediaPlayer
import XCTest
@testable import Coral

/// Task 384: the lock screen info follows every change to the track, pause, buffering and waiting, and the same
/// state is written once. mpv's events are fed by hand.
@MainActor
final class PlayerNowPlayingTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0
    private var afterLoad: (writes: Int, info: NowPlayingInfo?)!

    static func track(_ n: Int) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 200, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        player = Player()
        // mpv's first property events arrive on the main queue; let them pass first.
        try await Task.sleep(for: .milliseconds(200))
        player.autoplay = false
        player.play(tracks: [Self.track(1), Self.track(2)], from: "Test")
        afterLoad = (player.nowPlayingWrites, player.publishedNowPlaying)
        player.handleForTesting(.pause(false))
    }

    override func tearDown() async throws {
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private var info: NowPlayingInfo? { player.publishedNowPlaying }

    private func play(_ from: Double, _ to: Double) {
        for t in stride(from: from, through: to + 1e-9, by: 0.25) { player.handleForTesting(.timePos(t)) }
    }

    func testALoadWritesOnceWhenItsStateIsSet() {
        XCTAssertEqual(afterLoad.writes, 1)
        XCTAssertEqual(afterLoad.info?.title, "Track 1")
        XCTAssertEqual(afterLoad.info?.rate, 0)
    }

    func testLoadingStandsStillUntilAudioFlows() {
        XCTAssertEqual(info?.title, "Track 1")
        XCTAssertEqual(info?.rate, 0)
        player.handleForTesting(.fileLoaded)
        // Loaded, but the position has not moved yet.
        XCTAssertEqual(info?.rate, 0)
        player.handleForTesting(.timePos(0.06))
        XCTAssertEqual(info?.rate, 1)
        XCTAssertEqual(info?.elapsed, 0.06)
    }

    func testAStallStopsAndRestartsTheLockScreenClock() {
        player.handleForTesting(.fileLoaded)
        play(0.25, 10)
        player.handleForTesting(.buffering(true))
        XCTAssertEqual(info?.rate, 0)
        XCTAssertEqual(info?.elapsed, 10)
        player.handleForTesting(.buffering(false))
        XCTAssertEqual(info?.rate, 1)
        XCTAssertEqual(info?.elapsed, 10)
        XCTAssertEqual(player.position, 10)
    }

    func testBufferingEndingAfterTheFirstMovement() {
        // The position moved while mpv still reported the load: the clock starts when buffering ends.
        player.handleForTesting(.timePos(0.1))
        XCTAssertEqual(info?.rate, 0)
        player.handleForTesting(.fileLoaded)
        XCTAssertEqual(info?.rate, 1)
        XCTAssertEqual(info?.elapsed, 0.1)
    }

    func testPauseAndResume() {
        player.handleForTesting(.fileLoaded)
        play(0.25, 20)
        player.handleForTesting(.timePos(20.1))
        player.handleForTesting(.pause(true))
        XCTAssertEqual(info?.rate, 0)
        XCTAssertEqual(info?.playing, false)
        XCTAssertEqual(info?.elapsed, 20.1)
        player.handleForTesting(.pause(false))
        XCTAssertEqual(info?.rate, 1)
        XCTAssertEqual(info?.playing, true)
    }

    func testASeekWaitsAtTheTarget() {
        player.handleForTesting(.fileLoaded)
        play(0.25, 5)
        player.seek(to: 90)
        XCTAssertEqual(info?.elapsed, 90)
        XCTAssertEqual(info?.rate, 0)
        player.handleForTesting(.timePos(90.06))
        XCTAssertEqual(info?.elapsed, 90.06)
        XCTAssertEqual(info?.rate, 1)
    }

    func testTheSameStateIsWrittenOnce() {
        player.handleForTesting(.fileLoaded)
        play(0.25, 5)
        let writes = player.nowPlayingWrites
        player.handleForTesting(.buffering(false))
        player.handleForTesting(.fileLoaded)
        player.handleForTesting(.pause(false))
        XCTAssertEqual(player.nowPlayingWrites, writes)
        // Positions alone leave the lock screen to move its own clock.
        play(5.25, 30)
        XCTAssertEqual(player.nowPlayingWrites, writes)
    }

    func testTheArtworkIsMadeOncePerCover() throws {
        player.handleForTesting(.fileLoaded)
        let art = try XCTUnwrap(player.publishedArtwork)
        player.handleForTesting(.pause(true))
        player.handleForTesting(.pause(false))
        player.seek(to: 40)
        XCTAssertTrue(player.publishedArtwork === art)
    }

    func testTheNextTrackIsWritten() {
        player.handleForTesting(.fileLoaded)
        play(0.25, 5)
        player.setLoadedForTesting([0, 1])
        player.handleForTesting(.playlistPos(1))
        XCTAssertEqual(info?.title, "Track 2")
        XCTAssertEqual(info?.elapsed, 0)
    }
}
