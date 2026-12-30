import XCTest
@testable import Coral

/// A playlist page asks the server for the playlist when it opens. The answer can come after a change made on the page
/// meanwhile: it is older than the change, and must not undo it on the page.
@MainActor
final class PlaylistAnswerOrderTests: SignOutTestCase {
    private func playlist(_ tracks: [Int]) -> Playlist {
        let entries = tracks.enumerated().map { i, n in
            PlaylistTrack(id: "e\(n)", position: Int32(i), addedAt: Date(timeIntervalSince1970: 0), track: LocalFallbackTests.track(n))
        }
        return Playlist(id: "p", name: "P", description: "", trackCount: Int32(entries.count), durationInSeconds: 0, artworks: [],
                        createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0), tracks: entries)
    }

    private func answer(_ operation: String, _ p: Playlist) throws {
        let encoder = JSONEncoder()
        encoder.dateEncodingStrategy = .iso8601
        server.answer(operation, 200, body: String(decoding: try encoder.encode(p), as: UTF8.self))
    }

    private var page: [String]? { app.playlists.details["p"]?.tracks.map(\.id) }

    func testARemovedTrackStaysGoneWhenAnOlderAnswerComesLate() async throws {
        try signIn()
        try answer("GetPlaylist", playlist([1, 2]))
        await app.playlists.open("p")
        XCTAssertEqual(page, ["e1", "e2"])
        // The page asks again, and that answer waits until `release`.
        server.hold("GetPlaylist")
        let asked = server.paths("GetPlaylist").count
        let opening = Task { _ = await app.playlists.open("p") }
        await eventually("the page didn't ask") { server.paths("GetPlaylist").count > asked }

        try answer("RemovePlaylistTrack", playlist([2]))
        await app.playlists.remove(playlist([1, 2]).tracks[0], from: "p")
        XCTAssertEqual(page, ["e2"])

        server.release("GetPlaylist")
        await opening.value
        XCTAssertEqual(page, ["e2"], "the older answer brought the track back")
    }

    /// A removal that fails still puts the track back.
    func testAFailedRemovalPutsTheTrackBack() async throws {
        try signIn()
        try answer("GetPlaylist", playlist([1, 2]))
        await app.playlists.open("p")
        server.answer("RemovePlaylistTrack", 500)
        await app.playlists.remove(playlist([1, 2]).tracks[0], from: "p")
        XCTAssertEqual(page, ["e1", "e2"])
    }
}
