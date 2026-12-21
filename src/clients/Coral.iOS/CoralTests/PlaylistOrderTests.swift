import XCTest
@testable import Coral

/// Task 385: playlists keep their entries in position order when stored, so the page reads them as they are, and the
/// Playlists tab's sorts are made once per list.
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
}
