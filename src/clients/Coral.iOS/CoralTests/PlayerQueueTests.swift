import XCTest
@testable import Coral

/// Up next starts after the playing track (task 99): a 30-track playlist or album started at track 10 (index 9)
/// has Up next start at index 10, with the playing and played tracks above it.
@MainActor
final class PlayerQueueTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        // No AppModel: nothing is fetched or logged, and with no stream link nothing loads in mpv.
        player = Player()
    }

    override func tearDown() async throws {
        player.shuffle = false
        player.repeatMode = .off
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private static func track(_ n: Int) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 180, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private let tracks = (1...30).map { PlayerQueueTests.track($0) }

    private func start(_ context: PlaybackContext, shuffled: Bool) {
        player.shuffle = shuffled
        player.play(tracks: tracks, at: 9, from: "Test", playlist: context.kind == .playlist ? context.id : nil, context: context)
    }

    /// Titles from Up next's start to the end of the user's queue.
    private var upNext: [String] {
        guard let s = player.upNextStart else { return [] }
        return player.queueRows[s...].map(\.element.track.title)
    }

    private func checkInOrder(_ context: PlaybackContext) {
        start(context, shuffled: false)
        XCTAssertEqual(player.index, 9)
        XCTAssertEqual(player.current?.track.title, "Track 10")
        let s = try! XCTUnwrap(player.upNextStart)
        XCTAssertEqual(player.queueRows[s].offset, 10)
        XCTAssertEqual(upNext, (11...30).map { "Track \($0)" })
        // Scrolling up: the played tracks and the playing one sit above Up next.
        XCTAssertEqual(player.queueRows[..<s].map(\.offset), Array(0...9))
    }

    private func checkShuffled(_ context: PlaybackContext) {
        start(context, shuffled: true)
        XCTAssertEqual(player.current?.track.title, "Track 10")
        let s = try! XCTUnwrap(player.upNextStart)
        XCTAssertEqual(player.queueRows[s].offset, (player.index ?? -1) + 1)
        XCTAssertEqual(upNext.count, 29)
        XCTAssertEqual(Set(upNext), Set(tracks.map(\.title)).subtracting(["Track 10"]))
        // Shuffle off: the original order after the playing track.
        player.shuffle = false
        XCTAssertEqual(player.index, 9)
        XCTAssertEqual(upNext, (11...30).map { "Track \($0)" })
    }

    func testPlaylistInOrder() { checkInOrder(.playlist("p1")) }
    func testPlaylistShuffled() { checkShuffled(.playlist("p1")) }
    func testAlbumInOrder() { checkInOrder(.album("a1")) }
    func testAlbumShuffled() { checkShuffled(.album("a1")) }

    func testAutoplayedItemsAreNotInTheQueueRows() {
        start(.playlist("p1"), shuffled: false)
        player.playRecommendation(Self.track(99))
        XCTAssertEqual(player.current?.track.title, "Track 99")
        XCTAssertEqual(player.queue.count, 31)
        XCTAssertEqual(player.queueRows.count, 30)
        XCTAssertFalse(player.queueRows.contains { $0.element.auto })
        XCTAssertEqual(upNext.first, "Track 11")
    }

    /// Task 373: repeat does not change Up next. It never goes back to the first track.
    func testRepeatAllKeepsUpNextAfterThePlayingTrack() {
        player.play(tracks: tracks, at: 28, from: "Test")
        player.repeatMode = .all
        XCTAssertEqual(upNext, ["Track 30"])
        player.repeatMode = .one
        XCTAssertEqual(upNext, ["Track 30"])
    }

    /// Task 373: "This is the last track." shows on the last track with repeat off, and not with repeat on.
    func testLastTrackLine() {
        XCTAssertFalse(player.isLastTrack, "nothing plays")
        player.play(tracks: tracks, at: 9, from: "Test")
        XCTAssertFalse(player.isLastTrack)
        player.play(tracks: tracks, at: 29, from: "Test")
        XCTAssertTrue(player.isLastTrack)
        XCTAssertTrue(upNext.isEmpty)
        player.repeatMode = .all
        XCTAssertFalse(player.isLastTrack)
        player.repeatMode = .one
        XCTAssertFalse(player.isLastTrack)
    }

    /// A More like this pick after the last queued track is not the user's queue: nothing follows it, so the line shows.
    func testLastTrackWithAutoplayedItemAfter() {
        player.play(tracks: tracks, at: 29, from: "Test")
        player.playRecommendation(Self.track(99))
        XCTAssertEqual(player.current?.track.title, "Track 99")
        XCTAssertTrue(player.isLastTrack)
    }

    func testNothingPlayingOrNothingNext() {
        XCTAssertNil(player.upNextStart)
        player.play(tracks: tracks, at: 29, from: "Test")
        XCTAssertNil(player.upNextStart)
    }
}
