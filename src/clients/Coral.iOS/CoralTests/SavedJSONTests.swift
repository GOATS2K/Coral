import XCTest
@testable import Coral

/// Task 152: what the app saved before `sortIndex` and `genres` became required still loads.
final class SavedJSONTests: XCTestCase {
    /// `value` encoded as the app saves it, with `keys` taken out of every object (as an older app wrote it).
    private func saved(_ value: some Encodable, without keys: Set<String> = ["sortIndex", "genres"]) throws -> Data {
        func strip(_ v: Any) -> Any {
            if let a = v as? [Any] { return a.map(strip) }
            guard let d = v as? [String: Any] else { return v }
            return d.filter { !keys.contains($0.key) }.mapValues(strip)
        }
        let object = try JSONSerialization.jsonObject(with: JSONEncoder().encode(value))
        let data = try JSONSerialization.data(withJSONObject: strip(object))
        for key in keys { XCTAssertFalse(String(decoding: data, as: UTF8.self).contains("\"\(key)\"")) }
        return data
    }

    private func track(_ n: Int, disc: Int32 = 1) -> Track {
        var t = LocalFallbackTests.track(n)
        t.discNumber = disc
        return t
    }

    func testDownloadsIndexWithoutSortIndexOrGenresLoads() throws {
        let item = LocalFallbackTests.item(.album, "a1", [track(2), track(1, disc: 2), track(1)])
        let items = try XCTUnwrap(SavedJSON.decode([Downloads.Item].self, from: saved([item])))
        let tracks = items[0].entries.map(\.track)
        XCTAssertEqual(tracks.map(\.id), ["t2", "t1", "t1"])
        XCTAssertEqual(tracks.map(\.sortIndex), [2, 1001, 1])
        XCTAssertEqual(tracks.map(\.genres), [[], [], []])
        // Album order still goes by disc, then track number.
        XCTAssertEqual(Track.albumOrder(tracks).map(\.sortIndex), [1, 2, 1001])
    }

    func testAlbumDetailsWithoutGenresLoad() throws {
        let album = Album(id: "a1", name: "Album a1", artists: [.init(id: "ar1", name: "ar1", favorited: false)],
                          releaseYear: 2021, createdAt: Date(timeIntervalSince1970: 0), favorited: false)
        let detail = try XCTUnwrap(OfflineLibrary.detail(saved: nil, album: album, local: [track(1), track(2)]))
        let loaded = try XCTUnwrap(SavedJSON.decode([String: AlbumDetail].self, from: saved(["a1": detail])))
        XCTAssertEqual(loaded["a1"]?.genres, [])
        XCTAssertEqual(loaded["a1"]?.tracks.map(\.sortIndex), [1, 2])
    }

    func testHistorySongsWithoutSortIndexKeepTheirDetails() throws {
        var history = History()
        history.songs = ["t1": 3]
        history.songInfo = ["t1": track(1)]
        let loaded = try JSONDecoder().decode(History.self, from: SavedJSON.upgrade(saved(history)))
        XCTAssertEqual(loaded.songInfo["t1"]?.title, "Track 1")
        XCTAssertEqual(loaded.songs, ["t1": 3])
    }

    func testSortIndexTheServerSentIsKept() throws {
        var t = track(5)
        t.sortIndex = 0
        let data = try saved([t], without: ["genres"])
        XCTAssertEqual(SavedJSON.decode([Track].self, from: data)?.first?.sortIndex, 0)
    }

    func testCurrentDataIsLeftAlone() throws {
        var t = track(1)
        t.sortIndex = 7
        t.genres = []
        let data = try JSONEncoder().encode([t])
        XCTAssertEqual(SavedJSON.upgrade(data), data)
    }
}
