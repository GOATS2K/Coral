import MediaPlayer
import XCTest
@testable import Coral

/// Task 374: what the lock screen shows, for local playback and for another device's (Play on).
@MainActor
final class NowPlayingInfoTests: XCTestCase {
    private func item(_ n: Int) -> QueueItem { QueueItem(track: RemoteFixture.track(n), artwork: nil) }

    func testATrackPlayingHere() {
        let info = NowPlayingInfo.make(item: item(1), duration: 240, position: 12, paused: false, buffering: false)
        XCTAssertEqual(info, NowPlayingInfo(title: "Track 1", artist: "GZA", album: "Liquid Swords", duration: 240,
                                            elapsed: 12, rate: 1, playing: true))
        XCTAssertEqual(info?.dictionary[MPMediaItemPropertyTitle] as? String, "Track 1")
        XCTAssertEqual(info?.dictionary[MPNowPlayingInfoPropertyPlaybackRate] as? Double, 1)
    }

    func testPausedOrLoadingStandsStill() {
        XCTAssertEqual(NowPlayingInfo.make(item: item(1), duration: 240, position: 12, paused: true, buffering: false)?.rate, 0)
        let loading = NowPlayingInfo.make(item: item(1), duration: 240, position: 0, paused: false, buffering: true)
        XCTAssertEqual(loading?.rate, 0)
        XCTAssertEqual(loading?.playing, true)
    }

    func testAnotherDeviceFollowsTheArtist() {
        XCTAssertEqual(NowPlayingInfo.make(item: item(1), duration: 240, position: 0, paused: false, buffering: false,
                                           device: "Studio Mac")?.artist, "GZA · Studio Mac")
        let noArtist = QueueItem(track: RemoteFixture.track(1, artist: ""), artwork: nil)
        XCTAssertEqual(NowPlayingInfo.make(item: noArtist, duration: 240, position: 0, paused: false, buffering: false,
                                           device: "Studio Mac")?.artist, "Studio Mac")
    }

    func testNothingLoadedClearsTheInfo() {
        XCTAssertNil(NowPlayingInfo.make(item: nil, duration: 0, position: 0, paused: true, buffering: false))
    }

    // MARK: From the hub

    func testAnotherDevicePlayingShowsItsTrackWithThePositionBroughtUpToNow() throws {
        let h = RemoteFixture.make()
        // Reported at 61 s, 2 s before the server's clock: 63 s now.
        h.remote.stateChanged(RemoteFixture.state(revision: 2, current: 1, positionMs: 61_000, age: 2))
        let info = try XCTUnwrap(h.player.nowPlaying)
        XCTAssertTrue(h.player.isRemote)
        XCTAssertEqual(info.title, "Track 2")
        // The device that plays follows the artist.
        XCTAssertEqual(info.artist, "GZA · Studio Mac")
        XCTAssertEqual(info.album, "Liquid Swords")
        XCTAssertEqual(info.duration, 240)
        XCTAssertEqual(info.elapsed, 63, accuracy: 0.5)
        XCTAssertEqual(info.rate, 1)
    }

    func testAnotherDevicePausedStandsAtItsPosition() throws {
        let h = RemoteFixture.make(playing: false)
        let info = try XCTUnwrap(h.player.nowPlaying)
        XCTAssertEqual(info.title, "Track 1")
        XCTAssertEqual(info.elapsed, 61)
        XCTAssertEqual(info.rate, 0)
        XCTAssertFalse(info.playing)
    }

    func testAnInterludeShowsTheInterludesTrack() throws {
        let h = RemoteFixture.make()
        let interlude = HubItem(itemId: UUID().uuidString.lowercased(), trackId: "t9", auto: true, playlistId: nil,
                                track: RemoteFixture.track(9, artist: "RZA"))
        h.remote.stateChanged(RemoteFixture.state(revision: 2, positionMs: 5_000, interlude: interlude))
        let info = try XCTUnwrap(h.player.nowPlaying)
        XCTAssertEqual(info.title, "Track 9")
        XCTAssertEqual(info.artist, "RZA · Studio Mac")
    }

    func testNoCurrentItemClearsTheInfo() {
        let h = RemoteFixture.make()
        h.remote.stateChanged(RemoteFixture.state(revision: 2, current: nil))
        XCTAssertNil(h.player.nowPlaying)
    }

    func testTheOtherDeviceGoneShowsItsTrackPausedReadyToPlayHere() throws {
        let h = RemoteFixture.make()
        h.remote.stateChanged(RemoteFixture.state(revision: 2, active: nil))
        XCTAssertFalse(h.player.isRemote)
        let info = try XCTUnwrap(h.player.nowPlaying)
        XCTAssertEqual(info.title, "Track 1")
        // It plays here next: no device name.
        XCTAssertEqual(info.artist, "GZA")
        XCTAssertEqual(info.rate, 0)
    }

    func testPlayHereShowsLocalPlayback() throws {
        let h = RemoteFixture.make()
        h.remote.stateChanged(RemoteFixture.state(revision: 2, active: nil))
        h.remote.playHere()
        XCTAssertFalse(h.player.isRemote)
        XCTAssertEqual(h.player.nowPlaying?.title, "Track 1")
        XCTAssertTrue(h.sent.all.isEmpty)
    }

    func testSigningOutClearsTheInfo() {
        let h = RemoteFixture.make()
        h.remote.disconnect()
        XCTAssertNil(h.player.nowPlaying)
        XCTAssertFalse(h.player.isRemote)
    }
}

