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
}
