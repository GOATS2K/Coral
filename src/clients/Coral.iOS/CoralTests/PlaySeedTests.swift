import XCTest
@testable import Coral

/// Task 401: a play started from a recommendation is sent with its seed. More like this, autoplay and a radio send
/// the track it was recommended from; a playlist's suggestions send the playlist. At most one seed per play.
@MainActor
final class PlaySeedTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        // No AppModel: nothing is fetched or logged, and with no stream link nothing loads in mpv.
        player = Player()
        player.autoplay = false
    }

    override func tearDown() async throws {
        player.autoplay = true  // the stored default
        player.shuffle = false
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private static func track(_ n: Int, album: String = "a1") -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: 180, trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: album, name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private static func request(_ item: QueueItem) -> Components.Schemas.LogPlayRequest {
        APIPlaySink.request(id: UUID(), item: item)
    }

    // MARK: The request

    func testAPlayWithNoSeedSendsNone() {
        let body = Self.request(QueueItem(track: Self.track(1), artwork: nil, playlist: "p1"))
        XCTAssertEqual(body.trackId, "t1")
        XCTAssertEqual(body.playlistId, "p1")
        XCTAssertNil(body.seedTrackId)
        XCTAssertNil(body.seedPlaylistId)
    }

    func testASeedTrackIsSent() {
        let body = Self.request(QueueItem(track: Self.track(2), artwork: nil, seedTrackId: "t1"))
        XCTAssertEqual(body.seedTrackId, "t1")
        XCTAssertNil(body.seedPlaylistId)
    }

    func testASeedEqualToTheTrackIsNoSeed() {
        let body = Self.request(QueueItem(track: Self.track(1), artwork: nil, seedTrackId: "t1"))
        XCTAssertNil(body.seedTrackId)
        XCTAssertNil(body.seedPlaylistId)
    }

    func testASeedPlaylistIsSent() {
        var item = QueueItem(track: Self.track(1), artwork: nil)
        item.seedPlaylistId = "p1"
        let body = Self.request(item)
        XCTAssertEqual(body.seedPlaylistId, "p1")
        XCTAssertNil(body.seedTrackId)
        XCTAssertNil(body.playlistId)
    }

    func testOnlyOneSeedIsSent() {
        var item = QueueItem(track: Self.track(2), artwork: nil, seedTrackId: "t1")
        item.seedPlaylistId = "p1"
        let body = Self.request(item)
        XCTAssertEqual(body.seedTrackId, "t1")
        XCTAssertNil(body.seedPlaylistId)
    }

    // MARK: Where the seed comes from

    func testARadiosTracksHaveItsFirstTrackAsSeed() throws {
        let seed = Self.track(1)
        try player.playRadio([seed, Self.track(2, album: "a2"), Self.track(3, album: "a3")], for: seed)
        XCTAssertEqual(player.queue.map(\.seedTrackId), [nil, "t1", "t1"])
        XCTAssertEqual(player.queue.map(\.seedPlaylistId), [nil, nil, nil])
    }

    func testPlaylistSuggestionsHaveThePlaylistAsSeed() {
        player.play(tracks: [Self.track(5)], from: "Mix", seedPlaylist: "p1")
        XCTAssertEqual(player.queue.map(\.seedPlaylistId), ["p1"])
        XCTAssertEqual(player.queue.map(\.seedTrackId), [nil])
    }

    func testAnAlbumPlayHasNoSeed() {
        player.play(tracks: [Self.track(1), Self.track(2)], from: "Album", context: .album("a1"))
        XCTAssertEqual(player.queue.map(\.seedTrackId), [nil, nil])
        XCTAssertEqual(player.queue.map(\.seedPlaylistId), [nil, nil])
    }

    func testATappedRecommendationHasTheTrackItCameFrom() {
        player.play(tracks: [Self.track(1), Self.track(2)], from: "Album")
        player.setRecommendationsForTesting([Self.track(9, album: "a9")], seeds: ["t9": "t2"])
        player.playRecommendation(Self.track(9, album: "a9"))
        XCTAssertEqual(player.queue.first { $0.track.id == "t9" }?.seedTrackId, "t2")
    }

    func testATappedRecommendationWithNothingPlayingKeepsItsSeed() {
        player.setRecommendationsForTesting([Self.track(9, album: "a9")], seeds: ["t9": "t2"])
        player.playRecommendation(Self.track(9, album: "a9"))
        XCTAssertEqual(player.queue.map(\.seedTrackId), ["t2"])
    }

    func testAnAutoplayItemHasTheTrackItCameFrom() {
        player.play(tracks: [Self.track(1)], from: "Album")
        player.setRecommendationsForTesting([Self.track(9, album: "a9")], seeds: ["t9": "t1"])
        player.autoplay = true
        let auto = player.queue.last
        XCTAssertEqual(auto?.track.id, "t9")
        XCTAssertEqual(auto?.auto, true)
        XCTAssertEqual(auto?.picked, false)
        XCTAssertEqual(auto?.seedTrackId, "t1")
    }

    func testEachRecommendationTakesTheSeedThatRanksItHighest() {
        let seeds = Player.bestSeeds(["t1", "t5"], [
            [Self.track(7), Self.track(8), Self.track(9)],
            [Self.track(9), Self.track(8), Self.track(6)],
        ])
        XCTAssertEqual(seeds, ["t7": "t1", "t8": "t1", "t9": "t5", "t6": "t5"])
    }

    // MARK: Play on

    private func item(_ n: Int, auto: Bool = false, seed: String? = nil, picked: Bool = false) -> QueueItem {
        QueueItem(track: Self.track(n), artwork: nil, auto: auto, seedTrackId: seed, picked: picked)
    }

    /// The seed goes out in the queue report and comes back on the hub's items, so the device that plays the track
    /// sends it with the play.
    func testTheSeedTravelsOverPlayOn() throws {
        let out = try JSONSerialization.jsonObject(with: JSONEncoder().encode(
            HubItemReport(itemId: "i1", trackId: "t2", auto: true, playlistId: nil, seedTrackId: "t1"))) as? [String: Any]
        XCTAssertEqual(out?["seedTrackId"] as? String, "t1")
        let json = #"{"itemId":"i1","trackId":"t2","auto":false,"playlistId":null,"track":null,"seedTrackId":"t1"}"#
        XCTAssertEqual(try JSONDecoder().decode(HubItem.self, from: Data(json.utf8)).seedTrackId, "t1")
        let old = #"{"itemId":"i1","trackId":"t2","auto":false,"playlistId":null,"track":null}"#
        XCTAssertNil(try JSONDecoder().decode(HubItem.self, from: Data(old.utf8)).seedTrackId)
    }

    /// A More like this tap is reported as not auto, so other devices list it as queued; an autoplay item stays auto.
    /// Both keep their seed.
    func testAPickIsReportedAsNotAuto() {
        let pick = HubItemReport(item(2, auto: true, seed: "t1", picked: true))
        XCTAssertFalse(pick.auto)
        XCTAssertEqual(pick.seedTrackId, "t1")
        let autoplayed = HubItemReport(item(3, auto: true, seed: "t1"))
        XCTAssertTrue(autoplayed.auto)
        XCTAssertEqual(autoplayed.seedTrackId, "t1")
        XCTAssertFalse(HubItemReport(item(4)).auto)
    }
}
