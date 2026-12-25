import Foundation
import XCTest
@testable import Coral

/// Task 504: Sign out clears the listening history on the phone, and signing in brings back the albums the server knows.
@MainActor
final class SignOutHistoryTests: SignOutTestCase {
    // MARK: Helpers

    /// One play of track "t1" on album "a1" by artist "ar1", and a recent search.
    private func listen() {
        var t = PlayerNowPlayingTests.track(1)
        t.artists = [.init(id: "ar1", name: "Burial", favorited: false, role: .main)]
        player.play(tracks: [t], from: "Test")
        player.handleForTesting(.pause(false))
        for s in stride(from: 0.0, through: 5.25, by: 0.25) { player.handleForTesting(.timePos(s)) }
        var recent = RecentSearches.load()
        recent.add(.song(t))
    }

    private func assertNoHistory(_ line: UInt = #line) async {
        XCTAssertTrue(app.listening.history.songs.isEmpty, "songs", line: line)
        XCTAssertTrue(app.listening.history.artists.isEmpty, "artists", line: line)
        XCTAssertTrue(app.listening.history.albumPlayed.isEmpty, "albums", line: line)
        XCTAssertNil(app.listening.lastAlbum, line: line)
        XCTAssertTrue(app.listening.rankedArtists.isEmpty, line: line)
        XCTAssertTrue(RecentSearches.load().items.isEmpty, "recent searches", line: line)
        let saved = await library.load()
        XCTAssertTrue(saved.history.songs.isEmpty, "rows", line: line)
    }

    /// A library load that reaches the server, with one album by the artist.
    private func loadLibrary() async {
        server.answer("AllAlbums", 200, body: "[\(Self.album)]")
        await app.loadLibrary()
    }

    private static let album = """
        {"id":"a1","name":"Untrue","artists":[{"id":"ar1","name":"Burial","favorited":false}],"releaseYear":2007,
         "createdAt":"2026-12-01T10:00:00Z","favorited":false,"genres":[]}
        """
    private static let recent = """
        [{"kind":"Playlist","id":"p1","name":"Mix","subtitle":"","artworks":[],"lastPlayedAt":"2026-12-24T12:00:00Z"},
         {"kind":"Album","id":"a1","name":"Untrue","subtitle":"Burial","artworks":[],"lastPlayedAt":"2026-12-24T11:00:00Z"}]
        """

    private func serverHasPlays() {
        server.answer("RecentlyPlayed", 200, body: Self.recent)
        server.answer("MostPlayedAlbums", 200, body: "[\(Self.album)]")
    }

    // MARK: Clearing

    func testSignOutClearsTheHistory() async throws {
        try signIn()
        listen()
        XCTAssertEqual(app.listening.history.songs, ["t1": 1])
        app.signOut()
        await assertNoHistory()
        await eventually("the mark stayed") { !app.account.clearingHistory }
        try signIn(id: Self.userB, name: "bo", token: "t2")
        await assertNoHistory()
    }

    func testA401ThenTheSameUserKeepsTheHistory() async throws {
        try signIn()
        listen()
        app.sessionEnded()
        try signIn(token: "t2")
        XCTAssertEqual(app.listening.history.artists, ["ar1": 1])
        XCTAssertEqual(RecentSearches.load().items.count, 1)
        let saved = await library.load()
        XCTAssertEqual(saved.history.songs, ["t1": 1])
    }

    func testA401ThenAnotherUserSeesNoHistory() async throws {
        try signIn()
        listen()
        app.sessionEnded()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        await assertNoHistory()
    }

    /// The saved history is still loading when the user signs out: it must not come back.
    func testSignOutDuringTheLaunchsLoad() async throws {
        try signIn()
        listen()
        _ = await library.flush()
        await library.close()
        await store.close()
        await launch {
            do { try signIn() } catch { XCTFail("no sign-in: \(error)") }
            app.signOut()
        }
        await assertNoHistory()
    }

    func testClosedDuringTheClearTheNextLaunchFinishesIt() async throws {
        try signIn()
        listen()
        _ = await library.flush()
        await library.close()
        await store.close()
        PhoneAccount(defaults: marks).mark(clearingHistory: true)
        await launch()
        await assertNoHistory()
        await eventually("the mark stayed") { !app.account.clearingHistory }
    }

    func testRemoveAllDownloadsKeepsTheHistory() async throws {
        try signIn()
        listen()
        app.downloads.removeAll()
        await app.downloads.ready()
        XCTAssertEqual(app.listening.history.songs, ["t1": 1])
        XCTAssertFalse(app.account.clearingHistory)
    }

    /// Updated from a version that saved no account id: the username decides, and the history stays.
    func testAnUpdatedAppKeepsItsHistory() async throws {
        try signIn()
        listen()
        app.sessionEnded()
        app.account.forget()
        app.account.mark(historyMissing: false)
        try signIn(token: "t2")
        XCTAssertEqual(app.listening.history.songs, ["t1": 1])
        XCTAssertFalse(app.account.historyMissing, "it has a history")
    }

    // MARK: The server's history

    func testSigningInBringsTheHistoryBack() async throws {
        serverHasPlays()
        try signIn()
        listen()
        app.signOut()
        try signIn(token: "t2")
        await loadLibrary()
        await eventually("no history") { !app.account.historyMissing }
        XCTAssertEqual(app.listening.rankedArtists, ["ar1"])
        XCTAssertEqual(app.listening.lastAlbum, "a1")
        let saved = await library.load()
        XCTAssertEqual(saved.history.artists, ["ar1": 1])
        XCTAssertEqual(saved.history.albums, ["a1": 1])
        XCTAssertEqual(saved.history.lastAlbum, "a1")
        // Once is enough.
        await loadLibrary()
        try await Task.sleep(for: .milliseconds(50))
        XCTAssertEqual(server.calls.filter { $0 == "MostPlayedAlbums" }.count, 1)
    }

    /// Plays made while the history loads stay, and are not counted twice.
    func testPlaysMadeMeanwhileStay() async throws {
        serverHasPlays()
        server.hold("MostPlayedAlbums")
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedAlbums") }
        listen()
        listen()
        server.release("MostPlayedAlbums")
        await eventually("no history") { !app.account.historyMissing }
        XCTAssertEqual(app.listening.history.artists, ["ar1": 2])
        let saved = await library.load()
        XCTAssertEqual(saved.history.songs, ["t1": 2])
        XCTAssertEqual(saved.history.artists, ["ar1": 2])
    }

    func testSignOutDuringTheLoadChangesNothing() async throws {
        serverHasPlays()
        server.hold("MostPlayedAlbums")
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedAlbums") }
        app.signOut()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        server.release("MostPlayedAlbums")
        try await Task.sleep(for: .milliseconds(100))
        await assertNoHistory()
        XCTAssertTrue(app.account.historyMissing, "bo's own history is still to come")
    }

    func testAnInterruptedLoadRunsAgainAtTheNextLaunch() async throws {
        serverHasPlays()
        server.answer("MostPlayedAlbums", 500)
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedAlbums") }
        try await Task.sleep(for: .milliseconds(50))
        XCTAssertTrue(app.account.historyMissing)
        await library.close()
        await store.close()
        serverHasPlays()
        // The launch restores the session and loads the library.
        await launch()
        await eventually("no history") { app.listening.history.albums == ["a1": 1] }
    }

    func testTheHistoryFromTheAlbums() {
        func album(_ id: String, _ artist: String) -> Album {
            Album(id: id, name: id, artists: [.init(id: "ar-\(artist)", name: artist, favorited: false)], releaseYear: 2020, createdAt: .now, favorited: false)
        }
        func recent(_ kind: Components.Schemas.RecentlyPlayedKind, _ id: String, _ time: Double) -> RecentlyPlayed {
            .init(kind: kind, id: id, name: id, subtitle: "", artworks: [], lastPlayedAt: Date(timeIntervalSince1970: time))
        }
        let library = Dictionary(uniqueKeysWithValues: [album("x", "Burial"), album("y", variousArtists), album("z1", "Calibre")].map { ($0.id, $0) })
        // "gone" isn't in the library's list, and a playlist gives no date.
        let h = ListeningRestore.history(recent: [recent(.playlist, "p", 40), recent(.album, "y", 30), recent(.album, "x", 20), recent(.album, "gone", 10)],
                                         mostPlayed: [album("z1", "Calibre"), album("w", "Riya"), album("z2", "Calibre")], library: library)
        XCTAssertEqual(h.albums, ["z1": 3, "w": 2, "z2": 1, "x": 1, "y": 1, "gone": 1])
        XCTAssertEqual(h.artists, ["ar-Calibre": 4, "ar-Riya": 2, "ar-Burial": 1])
        XCTAssertEqual(h.albumPlayed, ["x": 20, "y": 30, "gone": 10])
        XCTAssertEqual(h.lastAlbum, "y")
    }
}
