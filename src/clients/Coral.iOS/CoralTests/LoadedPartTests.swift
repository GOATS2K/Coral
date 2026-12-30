import XCTest
@testable import Coral

/// Task 580: the part of the track the seek bar shows as loaded. Fake mpv events, no server; GrowingStreamTests checks
/// what a real mpv reports.
@MainActor
final class LoadedPartTests: XCTestCase {
    private var mpvBefore = 0

    override func setUp() async throws { mpvBefore = MPVLeaks.alive }
    override func tearDown() async throws { await MPVLeaks.assertBack(to: mpvBefore) }

    func testTheLoadedPartFollowsTheTrack() async throws {
        let player = Player(silentOutput: FakeSilentOutput())
        // Links never come: mpv stays out of it.
        player.fetchLink = { _, _ in nil }
        player.autoplay = false
        try await Task.sleep(for: .milliseconds(200))  // mpv's first events
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        func plays(_ url: String, from start: Double = 0) throws {
            player.playing = try TrackStream(url: XCTUnwrap(URL(string: url)), start: start)
            player.setLoadedForTesting([0, 1])
        }
        func reports(_ ranges: ClosedRange<Double>..., toEnd: Bool = false) {
            player.handleForTesting(.loaded(LoadedRanges(ranges: ranges, toEnd: toEnd)))
        }

        try plays("http://server/1")
        reports(0...150)
        XCTAssertNil(player.loadedPart, "the last file's, until mpv has the new one")
        player.handleForTesting(.fileLoaded)
        reports(0...20)
        XCTAssertEqual(player.loadedPart, 0...20)
        reports(0...35)
        XCTAssertEqual(player.loadedPart, 0...35)

        // Dragged ahead: the old part stays until something is loaded there.
        player.seek(to: 100)
        reports(0...35)
        XCTAssertEqual(player.loadedPart, 0...35)
        reports(0...35, 99.5...110)
        XCTAssertEqual(player.loadedPart, 99.5...110)
        reports(0...35, 99.5...199.8, toEnd: true)
        XCTAssertEqual(player.loadedPart, 99.5...200)
        // Back into what is there: mpv has nothing new to say.
        player.seek(to: 10)
        XCTAssertEqual(player.loadedPart, 0...35)

        // A stream that begins inside the track.
        try plays("http://server/1", from: 60)
        player.seek(to: 70)
        reports(0...30)
        XCTAssertEqual(player.loadedPart, 60...90)

        // The next track, a file on the phone: all of it.
        player.appended = TrackStream(url: URL(filePath: "/2.flac"))
        player.handleForTesting(.playlistPos(1))
        XCTAssertEqual(player.loadedPart, 0...200)
        reports(0...12)
        XCTAssertEqual(player.loadedPart, 0...200)

        // Another device takes over.
        player.remote = { _ in }
        player.halt()
        XCTAssertNil(player.loadedPart)
        reports(0...12)
        XCTAssertNil(player.loadedPart)
    }
}
