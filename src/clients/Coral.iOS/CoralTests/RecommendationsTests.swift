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

/// Task 467: the hidden tracks are saved on the phone, and never for another session.
@MainActor
final class HiddenTracksSessionTests: TracksTestCase {
    private var folder: URL!
    private var store: LibraryStore!

    override func setUp() async throws {
        try await super.setUp()
        folder = FileManager.default.temporaryDirectory.appending(path: "HiddenTracks-\(UUID().uuidString)", directoryHint: .isDirectory)
        store = LibraryStore(database: folder.appending(path: "Coral.sqlite"), offline: folder, defaults: "app.coral.ios.tests.hidden")
        app.recommendations.store = store
    }

    override func tearDown() async throws {
        await store.close()
        try? FileManager.default.removeItem(at: folder)
        try await super.tearDown()
    }

    private func saved() async -> Set<String> { await store.load().hidden }

    func testLoadHideAndRecommendAgainAreSaved() async {
        server.setHidden(["t1", "t2"])
        await app.recommendations.load()
        XCTAssertEqual(app.recommendations.hidden, ["t1", "t2"])
        app.recommendations.hide(TracksServer.track(3), player: player)
        await eventually("not hidden") { [self] in app.recommendations.isHidden("t3") }
        app.recommendations.recommendAgain(TracksServer.track(1), player: player)
        await eventually("still hidden") { [self] in !app.recommendations.isHidden("t1") }
        let saved = await saved()
        XCTAssertEqual(saved, ["t2", "t3"])
    }

    /// The answers come after Sign out, and after someone else signed in: they change and save nothing.
    func testAnswersOfAnOldSessionAreDropped() async throws {
        let r = app.recommendations
        for (operation, ask) in [("ExcludedTracks", { Task { await r.load() } }),
                                 ("ExcludeTrack", { r.hide(TracksServer.track(3), player: nil); return nil }),
                                 ("IncludeTrack", { r.recommendAgain(TracksServer.track(9), player: nil); return nil })] as [(String, () -> Task<Void, Never>?)] {
            for again in [false, true] {
                if app.api == nil { try signIn() }
                server.setHidden(["old"])
                server.hold(operation)
                let asked = server.calls.filter { $0.operation == operation }.count
                _ = ask()
                await eventually("nothing asked") { [self] in server.calls.filter { $0.operation == operation }.count > asked }
                app.signOut()
                if again { try signIn(token: "t2"); r.sync(["t9"]) }
                let version = r.version
                app.nav.queueNotice = nil
                server.release(operation)
                try await Task.sleep(for: .milliseconds(100))
                XCTAssertEqual(r.hidden, again ? ["t9"] : [], operation)
                XCTAssertEqual(r.version, version, operation)
                XCTAssertNil(app.nav.queueNotice, operation)
                let saved = await saved()
                XCTAssertEqual(saved, again ? ["t9"] : [], operation)
            }
        }
    }

    /// Rows an earlier account left (Coral was closed right after Sign out) go when someone signs in, before anything is saved for them.
    func testASignInClearsWhatAnEarlierAccountLeft() async throws {
        app.signOut()
        store.send(.hidden(["old"]))
        try signIn(token: "t2")
        app.recommendations.apply(saved: ["old"])
        XCTAssertTrue(app.recommendations.hidden.isEmpty)
        app.recommendations.hide(TracksServer.track(3), player: nil)
        await eventually("not hidden") { [self] in app.recommendations.isHidden("t3") }
        let saved = await saved()
        XCTAssertEqual(saved, ["t3"])
    }
}
