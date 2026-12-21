import XCTest
@testable import Coral

/// Task 324: Like and Dislike on recommended tracks. Rating, changing and removing a rating, a failed save, offline,
/// loading what the server has, and which tracks can be rated.
@MainActor
final class RatingsTests: XCTestCase {
    /// What the fake server got, in order.
    private enum Call: Equatable {
        case put(String, Rating, RateContext)
        case clear(String, RateContext.Seed)
        case list(RateContext.Seed)
    }

    private var calls: [Call] = []
    private var failing = false
    private var saved: [RateContext.Seed: [RatingsServer.Saved]] = [:]
    private var ratings: Ratings!

    override func setUp() async throws {
        calls = []; failing = false; saved = [:]
        ratings = Ratings()
        ratings.testServer = RatingsServer(
            list: { [unowned self] seed in calls.append(.list(seed)); return saved[seed] ?? [] },
            put: { [unowned self] id, r, ctx in calls.append(.put(id, r, ctx)); if failing { throw APIError.unreachable } },
            clear: { [unowned self] id, seed in calls.append(.clear(id, seed)); if failing { throw APIError.unreachable } })
    }

    private static func track(_ n: Int) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 180, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private let fromSeed = RateContext.track("t1", .moreLikeThis)

    // MARK: Rating, changing, removing

    func testLikeSavesTheRatingForTheSeed() async {
        let ok = await ratings.rate(.up, track: Self.track(2), fromSeed)
        XCTAssertTrue(ok)
        XCTAssertEqual(calls, [.put("t2", .up, fromSeed)])
        XCTAssertEqual(ratings.rating("t2", fromSeed), .up)
    }

    func testDislikeReplacesLike() async {
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        await ratings.rate(.down, track: Self.track(2), fromSeed)
        XCTAssertEqual(calls, [.put("t2", .up, fromSeed), .put("t2", .down, fromSeed)])
        XCTAssertEqual(ratings.rating("t2", fromSeed), .down)
    }

    func testChoosingTheSameRatingAgainRemovesIt() async throws {
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        ratings.choose(.up, track: Self.track(2), fromSeed)
        // choose runs the save in a Task: the change shows at once, the DELETE follows.
        XCTAssertNil(ratings.rating("t2", fromSeed))
        try await waitFor { self.calls.count == 2 }
        XCTAssertEqual(calls.last, .clear("t2", .track("t1")))
    }

    func testChoosingTheOtherRatingChangesIt() async throws {
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        ratings.choose(.down, track: Self.track(2), fromSeed)
        XCTAssertEqual(ratings.rating("t2", fromSeed), .down)
        try await waitFor { self.calls.count == 2 }
        XCTAssertEqual(calls.last, .put("t2", .down, fromSeed))
    }

    func testRemovingARatingTheServerDoesNotHaveCountsAsRemoved() async {
        ratings.testServer?.clear = { _, _ in throw APIError.notFound("No rating to remove.") }
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        let ok = await ratings.rate(nil, track: Self.track(2), fromSeed)
        XCTAssertTrue(ok)
        XCTAssertNil(ratings.rating("t2", fromSeed))
        XCTAssertTrue(ratings.failed.isEmpty)
    }

    func testRatingsAreKeptPerSeed() async {
        let other = RateContext.track("t9", .radio)
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        await ratings.rate(.down, track: Self.track(2), other)
        XCTAssertEqual(ratings.rating("t2", fromSeed), .up)
        XCTAssertEqual(ratings.rating("t2", other), .down)
        XCTAssertNil(ratings.rating("t2", nil))
    }

    func testAPlaylistRatingSendsThePlaylist() async {
        let ctx = RateContext.playlist("p1")
        await ratings.rate(.down, track: Self.track(2), ctx)
        await ratings.rate(nil, track: Self.track(2), ctx)
        XCTAssertEqual(ctx.source, .playlistRecommendations)
        XCTAssertEqual(calls, [.put("t2", .down, ctx), .clear("t2", .playlist("p1"))])
        XCTAssertNil(ratings.rating("t2", fromSeed))
    }

    // MARK: Failing and offline

    func testAFailedSavePutsTheOldRatingBack() async {
        await ratings.rate(.up, track: Self.track(2), fromSeed)
        failing = true
        let ok = await ratings.rate(.down, track: Self.track(2), fromSeed)
        XCTAssertFalse(ok)
        XCTAssertEqual(ratings.rating("t2", fromSeed), .up)
        XCTAssertEqual(ratings.failed, ["t2"])
    }

    func testAFailedRemovePutsTheRatingBack() async {
        await ratings.rate(.down, track: Self.track(2), fromSeed)
        failing = true
        await ratings.rate(nil, track: Self.track(2), fromSeed)
        XCTAssertEqual(ratings.rating("t2", fromSeed), .down)
    }

    func testOfflineChangesNothing() async {
        ratings.testOffline = true
        let ok = await ratings.rate(.up, track: Self.track(2), fromSeed)
        XCTAssertFalse(ok)
        XCTAssertTrue(calls.isEmpty)
        XCTAssertNil(ratings.rating("t2", fromSeed))
    }

    // MARK: Loading

    func testLoadFillsTheSeedsRatingsOnce() async {
        saved[.track("t1")] = [.init(trackId: "t2", rating: .up), .init(trackId: "t3", rating: .down)]
        await ratings.load(.track("t1"))
        await ratings.load(.track("t1"))
        XCTAssertEqual(calls, [.list(.track("t1"))])
        XCTAssertEqual(ratings.rating("t2", fromSeed), .up)
        XCTAssertEqual(ratings.rating("t3", fromSeed), .down)
    }

    func testARatingMadeHereWinsOverALaterLoad() async {
        saved[.track("t1")] = [.init(trackId: "t2", rating: .up)]
        await ratings.rate(.down, track: Self.track(2), fromSeed)
        await ratings.load(.track("t1"))
        XCTAssertEqual(ratings.rating("t2", fromSeed), .down)
    }

    func testResetForgetsEverything() async {
        saved[.track("t1")] = [.init(trackId: "t2", rating: .up)]
        await ratings.load(.track("t1"))
        ratings.reset()
        XCTAssertNil(ratings.rating("t2", fromSeed))
        await ratings.load(.track("t1"))
        XCTAssertEqual(calls, [.list(.track("t1")), .list(.track("t1"))])
    }

    // MARK: Which tracks can be rated

    private func item(_ n: Int, auto: Bool = false, seed: String? = nil, picked: Bool = false) -> QueueItem {
        QueueItem(track: Self.track(n), artwork: nil, auto: auto, seedTrackId: seed, picked: picked)
    }

    func testTracksThatCanNotBeRated() {
        XCTAssertNil(RateContext.playing(nil, context: nil))
        // An album track and a track the user queued.
        XCTAssertNil(RateContext.playing(item(2), context: .album("a1")))
        XCTAssertNil(RateContext.playing(item(2), context: nil))
        // The radio's own first track.
        XCTAssertNil(RateContext.playing(item(1), context: .radio("t1")))
        // A seed that is the track itself.
        XCTAssertNil(RateContext.playing(item(2, auto: true, seed: "t2"), context: nil))
        // An autoplay item whose seed isn't known.
        XCTAssertNil(RateContext.playing(item(2, auto: true), context: .playlist("p1")))
    }

    func testTracksThatCanBeRated() {
        XCTAssertEqual(RateContext.playing(item(2, auto: true, seed: "t1", picked: true), context: .album("a1")), .track("t1", .moreLikeThis))
        XCTAssertEqual(RateContext.playing(item(2, auto: true, seed: "t1"), context: .album("a1")), .track("t1", .autoplay))
        XCTAssertEqual(RateContext.playing(item(3), context: .radio("t1")), .track("t1", .radio))
        // Mirrored from the web over Play on: a More like this click is not auto and carries its seed.
        XCTAssertEqual(RateContext.playing(item(2, seed: "t1"), context: nil), .track("t1", .moreLikeThis))
    }

    // MARK: Seeds in the player

    func testEachRecommendationTakesTheSeedThatRanksItHighest() {
        let seeds = Player.bestSeeds(["t1", "t5"], [
            [Self.track(7), Self.track(8), Self.track(9)],
            [Self.track(9), Self.track(8), Self.track(6)],
        ])
        XCTAssertEqual(seeds, ["t7": "t1", "t8": "t1", "t9": "t5", "t6": "t5"])
    }

    func testAMoreLikeThisTapCarriesItsSeed() async {
        let mpvBefore = MPVLeaks.alive
        do {
            let player = Player()
            player.mirror(.init(items: [item(1)], index: 0, playing: false, position: 0, shuffle: false, unshuffled: [],
                                repeatMode: .off, autoplay: false, context: nil, source: "Test"))
            player.setRecommendationsForTesting([Self.track(7)], seeds: ["t7": "t1"])
            XCTAssertEqual(player.rateContext(forRecommendation: Self.track(7)), .track("t1", .moreLikeThis))
            XCTAssertNil(player.rateContext(forRecommendation: Self.track(8)))
            player.playRecommendation(Self.track(7))
            XCTAssertEqual(player.current?.track.id, "t7")
            XCTAssertEqual(player.current?.seedTrackId, "t1")
            XCTAssertEqual(player.current?.picked, true)
            XCTAssertEqual(RateContext.playing(player.current, context: player.context), .track("t1", .moreLikeThis))
        }
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    /// Play on: the seed goes out in the queue report and comes back on the hub's items.
    func testTheSeedTravelsOverPlayOn() throws {
        let out = try JSONSerialization.jsonObject(with: JSONEncoder().encode(
            HubItemReport(itemId: "i1", trackId: "t2", auto: true, playlistId: nil, seedTrackId: "t1"))) as? [String: Any]
        XCTAssertEqual(out?["seedTrackId"] as? String, "t1")
        let json = #"{"itemId":"i1","trackId":"t2","auto":false,"playlistId":null,"track":null,"seedTrackId":"t1"}"#
        XCTAssertEqual(try JSONDecoder().decode(HubItem.self, from: Data(json.utf8)).seedTrackId, "t1")
        let old = #"{"itemId":"i1","trackId":"t2","auto":false,"playlistId":null,"track":null}"#
        XCTAssertNil(try JSONDecoder().decode(HubItem.self, from: Data(old.utf8)).seedTrackId)
    }

    /// A More like this tap is reported as not auto, so the web and Desktop rate it as MoreLikeThis; an autoplay item
    /// stays auto (Autoplay there).
    func testAPickIsReportedAsNotAuto() {
        let pick = HubItemReport(item(2, auto: true, seed: "t1", picked: true))
        XCTAssertFalse(pick.auto)
        XCTAssertEqual(pick.seedTrackId, "t1")
        let autoplayed = HubItemReport(item(3, auto: true, seed: "t1"))
        XCTAssertTrue(autoplayed.auto)
        XCTAssertFalse(HubItemReport(item(4)).auto)
    }

    private func waitFor(_ done: @escaping () -> Bool) async throws {
        for _ in 0..<100 where !done() { try await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(done())
    }
}
