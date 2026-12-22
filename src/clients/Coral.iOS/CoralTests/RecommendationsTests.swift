import XCTest
@testable import Coral

/// Task 119: a track hidden from recommendations leaves More like this and the autoplay items that haven't
/// played; the playing item and the user's own items stay. With Play on, the other device is told to remove them.
@MainActor
final class RecommendationsTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        // No AppModel: nothing is fetched, and with no stream link nothing loads in mpv.
        player = Player()
    }

    override func tearDown() async throws {
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private static func track(_ n: Int) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 180, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private func item(_ n: Int, auto: Bool = false) -> QueueItem { QueueItem(track: Self.track(n), artwork: nil, auto: auto) }

    /// Played: mine t1, auto t9. Playing: auto t9. Then mine t2, auto t9, auto t8, auto t9.
    private lazy var items = [item(1), item(9, auto: true), item(9, auto: true), item(2), item(9, auto: true), item(8, auto: true), item(9, auto: true)]

    private func show(_ items: [QueueItem]) {
        player.mirror(.init(items: items, index: 2, playing: false, position: 0, shuffle: false, unshuffled: [],
                            repeatMode: .off, autoplay: false, context: nil, source: "Test"))
    }

    func testDropsUnplayedAutoplayItemsAndMoreLikeThis() {
        show(items)
        player.setRecommendationsForTesting([Self.track(8), Self.track(9), Self.track(7)])
        player.dropRecommendation("t9")
        XCTAssertEqual(player.queue.map(\.id), [items[0], items[1], items[2], items[3], items[5]].map(\.id))
        XCTAssertEqual(player.current?.id, items[2].id)
        XCTAssertEqual(player.recommendations.map(\.id), ["t8", "t7"])
        XCTAssertEqual(player.shownRecommendations.map(\.id), ["t8", "t7"])
    }

    func testKeepsTheUsersOwnItems() {
        let mine = [item(1), item(2), item(9), item(9, auto: true)]
        player.mirror(.init(items: mine, index: 1, playing: false, position: 0, shuffle: false, unshuffled: [],
                            repeatMode: .off, autoplay: false, context: nil, source: "Test"))
        player.dropRecommendation("t9")
        XCTAssertEqual(player.queue.map(\.id), mine.prefix(3).map(\.id))
    }

    func testPlayOnSendsOneRemove() {
        var sent: [HubCommand] = []
        player.remote = { sent.append($0) }
        show(items)
        player.dropRecommendation("t9")
        XCTAssertEqual(sent.count, 1)
        XCTAssertEqual(sent.first?.kind, .Remove)
        XCTAssertEqual(sent.first?.itemIds, [items[4], items[6]].map(\.id.hub))
        // The other device removes them; the mirror here is unchanged until it reports back.
        XCTAssertEqual(player.queue.count, items.count)
    }

    /// The Settings list's load sets what's hidden (changes made on another device), without bumping `version`.
    func testSyncFollowsTheServerList() {
        let r = Recommendations()
        r.sync(["t1", "t2"])
        XCTAssertTrue(r.isHidden("t1"))
        XCTAssertEqual(r.hidden.count, 2)
        r.sync(["t2"])
        XCTAssertFalse(r.isHidden("t1"))
        XCTAssertEqual(r.version, 0)
    }
}
