import XCTest
@testable import Coral

/// Task 385: playlists keep their entries in position order when stored, so the page reads them as they are, and the
/// Playlists tab's sorts are made once per list.
@MainActor
final class PlaylistOrderTests: XCTestCase {
    private func playlist(_ positions: [Int32]) -> Playlist {
        let entries = positions.enumerated().map { i, p in
            PlaylistTrack(id: "e\(i)", position: p, addedAt: Date(timeIntervalSince1970: 0), track: LocalFallbackTests.track(i + 1))
        }
        return Playlist(id: "p", name: "P", description: "", trackCount: Int32(entries.count), durationInSeconds: 0, artworks: [],
                        createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0), tracks: entries)
    }

    func testEntriesComeOutInPositionOrder() {
        let p = Playlists.ordered(playlist([3, 0, 2, 1]))
        XCTAssertEqual(p.tracks.map(\.position), [0, 1, 2, 3])
        XCTAssertEqual(p.tracks.map(\.track.id), playlist([3, 0, 2, 1]).orderedTracks.map(\.id), "as the page sorted them")
        let sorted = playlist([0, 1, 2])
        XCTAssertEqual(Playlists.ordered(sorted).tracks.map(\.id), sorted.tracks.map(\.id))
        XCTAssertTrue(Playlists.ordered(playlist([])).tracks.isEmpty)
    }

    func testTabSortsMatchTheOldCode() {
        func summary(_ id: String, _ name: String, created: Double, updated: Double) -> PlaylistSummary {
            PlaylistSummary(id: id, name: name, description: "", trackCount: 0, durationInSeconds: 0, artworks: [],
                            createdAt: Date(timeIntervalSince1970: created), updatedAt: Date(timeIntervalSince1970: updated))
        }
        let list = [summary("1", "Late night", created: 3, updated: 5), summary("2", "dnb", created: 1, updated: 9),
                    summary("3", "Track 10", created: 2, updated: 5), summary("4", "Track 2", created: 2, updated: 1)]
        XCTAssertEqual(Playlists.sort(list, by: "name").map(\.id), ["2", "1", "4", "3"])
        XCTAssertEqual(Playlists.sort(list, by: "added").map(\.id), ["1", "3", "4", "2"])
        XCTAssertEqual(Playlists.sort(list, by: "recent").map(\.id), ["2", "1", "3", "4"])
    }

    private func tempFile() -> URL {
        FileManager.default.temporaryDirectory.appending(path: "playlists-\(UUID().uuidString).json")
    }

    /// A playlist the server sends out of order is stored, returned and saved in position order.
    func testOpenStoresEntriesInPositionOrder() async throws {
        let file = tempFile()
        defer { try? FileManager.default.removeItem(at: file) }
        let app = AppModel()
        let store = Playlists(file: file)
        store.app = app
        let sent = playlist([2, 0, 1])
        let p = await store.open("p") { sent }
        XCTAssertEqual(p?.tracks.map(\.position), [0, 1, 2])
        XCTAssertEqual(store.details["p"]?.tracks.map(\.position), [0, 1, 2])
        XCTAssertEqual(store.local("p")?.tracks.map(\.track.id), sent.orderedTracks.map(\.id))
    }

    /// Playlists saved by an older version, out of order, load in position order.
    func testTheSavedFileLoadsInPositionOrder() throws {
        let file = tempFile()
        defer { try? FileManager.default.removeItem(at: file) }
        let saved = Playlists.Saved(list: [], favourites: nil, details: ["p": playlist([3, 1, 0, 2])])
        try JSONEncoder().encode(saved).write(to: file)
        let store = Playlists(file: file)
        XCTAssertEqual(store.details["p"]?.tracks.map(\.position), [0, 1, 2, 3])
        XCTAssertEqual(store.list, [])
    }

    /// A playlist built from its download keeps the downloaded order, which is its position order.
    func testADownloadedPlaylistIsInPositionOrder() throws {
        let tracks = [3, 1, 2].map { LocalFallbackTests.track($0) }
        let p = try XCTUnwrap(Playlists.playlist("p1", download: LocalFallbackTests.item(.playlist, "p1", tracks), summary: nil))
        XCTAssertEqual(p.tracks.map(\.position), [0, 1, 2])
        XCTAssertEqual(p.tracks.map(\.track.id), ["t3", "t1", "t2"])
        XCTAssertEqual(Playlists.ordered(p).tracks.map(\.id), p.tracks.map(\.id))
    }
}
