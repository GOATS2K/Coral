import XCTest
@testable import Coral

/// Track radio (task 121): the queue it plays, how it goes to the playback hub, and hub kinds this app
/// doesn't know yet.
@MainActor
final class RadioTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        // No AppModel: nothing is fetched or logged, and with no stream link nothing loads in mpv.
        player = Player()
    }

    override func tearDown() async throws {
        player.shuffle = false
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private static func track(_ n: Int, album: String = "a1") -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 180, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: album, name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    func testRadioPlaysTheSeedFirstInOrderWithShuffleOff() throws {
        let seed = Self.track(1)
        let radio = [seed] + (2...12).map { Self.track($0, album: "a\($0)") }
        player.shuffle = true
        try player.playRadio(radio, for: seed)
        XCTAssertFalse(player.shuffle)
        XCTAssertEqual(player.index, 0)
        XCTAssertEqual(player.queue.map(\.track.id), radio.map(\.id))
        XCTAssertEqual(player.context, .radio("t1"))
        XCTAssertEqual(player.source, "Track 1 radio")
    }

    func testAnEmptyRadioLeavesTheQueueAlone() {
        let album = (1...3).map { Self.track($0) }
        player.play(tracks: album, at: 1, from: "Album", context: .album("a1"))
        XCTAssertThrowsError(try player.playRadio([], for: Self.track(9))) { error in
            guard case APIError.notFound = error else { return XCTFail("expected notFound, got \(error)") }
        }
        XCTAssertEqual(player.queue.map(\.track.id), album.map(\.id))
        XCTAssertEqual(player.index, 1)
        XCTAssertEqual(player.context, .album("a1"))
    }

    func testRadioGoesToTheHubAsOtherWithTheSeedAndNoName() {
        let c = Player.hubContext(.radio("t1"), source: "Track 1 radio", playlist: nil)
        XCTAssertEqual(c, HubContext(kind: .Other, id: "t1", name: nil))
        // And back: Other is no page.
        XCTAssertNil(Player.context(c))
    }

    func testUnknownHubKindsDecodeAsOther() throws {
        let json = Data(#"{"kind":"Radio","id":"t1"}"#.utf8)
        let c = try JSONDecoder().decode(HubContext.self, from: json)
        XCTAssertEqual(c.kind, .Other)
        XCTAssertEqual(c.id, "t1")
        XCTAssertEqual(try JSONDecoder().decode(HubContext.self, from: Data(#"{"kind":"Album","id":"a1"}"#.utf8)).kind, .Album)
    }
}
