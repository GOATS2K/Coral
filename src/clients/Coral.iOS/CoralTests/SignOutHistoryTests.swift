import Foundation
import XCTest
@testable import Coral

/// Task 504: Sign out clears the listening history on the phone, sends the plays the server doesn't have, and signing in
/// brings back what the server knows.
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
        XCTAssertTrue(saved.unsent.isEmpty, "unsent rows", line: line)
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

    /// The server knows three plays of "t9" on album "a1".
    private func serverHasPlays() {
        let track = """
            {"id":"t9","title":"Archangel","durationInSeconds":200,"trackNumber":2,"discNumber":1,"sortIndex":2,
             "artists":[{"id":"ar1","name":"Burial","favorited":false,"role":"Main"}],"album":\(Self.album),"genres":[],
             "favorited":false,"format":{"sampleRate":44100,"bitrate":1000}}
            """
        server.answer("RecentlyPlayed", 200, body: Self.recent)
        server.answer("MostPlayedAlbums", 200, body: "[\(Self.album)]")
        server.answer("MostPlayedArtistTracks", 200, body: """
            {"availableRecords":0,"totalRecords":1,"resultCount":1,"data":[{"track":\(track),"playCount":3,"lastPlayedAt":"2026-12-24T11:00:00Z"}]}
            """)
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
        XCTAssertTrue(app.unsent.plays.isEmpty)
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

    // MARK: Plays the server doesn't have

    /// A play while the server fails, up to 5 s heard, then paused.
    private func listenWithNoServer() async {
        server.answer("LogPlay", 503)
        listen()
        player.handleForTesting(.pause(true))
        await eventually("the play wasn't kept") { app.unsent.plays.first?.seconds == 5 }
    }

    func testSignOutSendsUnsentPlaysFirst() async throws {
        try signIn()
        let start = Date()
        await listenWithNoServer()
        XCTAssertFalse(server.calls.contains("UpdatePlay"), "the server doesn't know this play")
        let id = try XCTUnwrap(app.unsent.plays.first?.id)
        server.answer("LogPlay", 204)
        app.signOut()
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertEqual(server.calls.filter { ["LogPlay", "UpdatePlay", "Logout"].contains($0) }, ["LogPlay", "LogPlay", "UpdatePlay", "Logout"])
        let body = try XCTUnwrap(server.sent("LogPlay").last?.body)
        let sent = try XCTUnwrap(JSONSerialization.jsonObject(with: Data(body.utf8)) as? [String: Any])
        XCTAssertEqual(sent["id"] as? String, id)
        XCTAssertEqual(sent["trackId"] as? String, "t1")
        let playedAt = try Date(XCTUnwrap(sent["playedAt"] as? String), strategy: .iso8601)
        XCTAssertEqual(playedAt.timeIntervalSince(start), 0, accuracy: 2)
        XCTAssertTrue(server.sent("UpdatePlay").last?.body.contains("5") == true)
        await assertNoHistory()
    }

    func testWithNoAnswerTheyAreLostAndNobodyElseSendsThem() async throws {
        try signIn()
        await listenWithNoServer()
        app.signOut()
        XCTAssertTrue(app.unsent.plays.isEmpty)
        await eventually("no logout") { server.calls.contains("Logout") }
        let tries = server.sent("LogPlay").count
        XCTAssertEqual(tries, 2, "one try at Sign out")
        server.answer("LogPlay", 204)
        try signIn(id: Self.userB, name: "bo", token: "t2")
        await loadLibrary()
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertEqual(server.sent("LogPlay").count, tries)
        await assertNoHistory()
    }

    /// A play that fails after Sign out stays out of the next user's list.
    func testALateFailureStaysOutOfTheNextUsersList() async throws {
        try signIn()
        server.answer("LogPlay", 503)
        server.hold("LogPlay")
        listen()
        app.signOut()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        server.release("LogPlay")
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertTrue(app.unsent.plays.isEmpty)
        let saved = await library.load()
        XCTAssertTrue(saved.unsent.isEmpty)
    }

    func testAfterA401TheSameUsersPlaysAreSent() async throws {
        try signIn()
        await listenWithNoServer()
        app.sessionEnded()
        XCTAssertEqual(app.unsent.plays.count, 1)
        server.answer("LogPlay", 204)
        try signIn(token: "t2")
        await loadLibrary()
        await eventually("not sent") { app.unsent.plays.isEmpty }
        XCTAssertTrue(server.calls.contains("UpdatePlay"))
        let saved = await library.load()
        XCTAssertTrue(saved.unsent.isEmpty)
    }

    func testUnsentPlaysSurviveARelaunch() async throws {
        try signIn()
        await listenWithNoServer()
        let plays = app.unsent.plays
        _ = await library.flush()
        await library.close()
        await store.close()
        await launch()
        XCTAssertEqual(app.unsent.plays.map(\.id), plays.map(\.id))
        XCTAssertEqual(app.unsent.plays.map(\.seconds), [5])
        XCTAssertNotNil(app.unsent.plays.first?.request.playedAt)
    }

    func testAPlayTheServerRefusesIsDropped() async throws {
        try signIn()
        await listenWithNoServer()
        server.answer("LogPlay", 404)
        await loadLibrary()
        await eventually("still in the list") { app.unsent.plays.isEmpty }
        XCTAssertNotNil(app.api)
    }

    func testWhatIsKept() {
        for e in [APIError.unreachable, .timedOut, .unauthorized, .server(""), .forbidden("")] { XCTAssertTrue(UnsentPlays.keeps(e), "\(e)") }
        for e in [APIError.notFound(""), .refused("")] { XCTAssertFalse(UnsentPlays.keeps(e), "\(e)") }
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
        XCTAssertEqual(app.listening.history.songs, ["t9": 3])
        XCTAssertEqual(app.listening.rankedArtists, ["ar1"])
        XCTAssertEqual(app.listening.lastAlbum, "a1")
        let saved = await library.load()
        XCTAssertEqual(saved.history.artists, ["ar1": 3])
        XCTAssertEqual(saved.history.lastAlbum, "a1")
        // Once is enough.
        let asked = server.calls.filter { $0 == "MostPlayedAlbums" }.count
        await loadLibrary()
        try await Task.sleep(for: .milliseconds(50))
        XCTAssertEqual(server.calls.filter { $0 == "MostPlayedAlbums" }.count, asked)
    }

    /// A play made while the history loads stays, and its album isn't counted twice.
    func testPlaysMadeMeanwhileStay() async throws {
        serverHasPlays()
        server.hold("MostPlayedArtistTracks")
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedArtistTracks") }
        listen()
        server.release("MostPlayedArtistTracks")
        await eventually("no history") { !app.account.historyMissing }
        XCTAssertEqual(app.listening.history.songs, ["t1": 1, "t9": 3])
        XCTAssertEqual(app.listening.history.artists, ["ar1": 3])
        let saved = await library.load()
        XCTAssertEqual(saved.history.songs, ["t1": 1, "t9": 3])
        XCTAssertEqual(saved.history.artists, ["ar1": 3])
    }

    func testSignOutDuringTheLoadChangesNothing() async throws {
        serverHasPlays()
        server.hold("MostPlayedArtistTracks")
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedArtistTracks") }
        app.signOut()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        server.release("MostPlayedArtistTracks")
        try await Task.sleep(for: .milliseconds(100))
        await assertNoHistory()
        XCTAssertTrue(app.account.historyMissing, "bo's own history is still to come")
    }

    func testAFailedLoadRunsAgainAfterALaunch() async throws {
        serverHasPlays()
        server.answer("MostPlayedAlbums", 500)
        try signIn()
        await loadLibrary()
        await eventually("not asked") { server.calls.contains("MostPlayedAlbums") }
        try await Task.sleep(for: .milliseconds(50))
        XCTAssertTrue(app.account.historyMissing)
        XCTAssertTrue(app.listening.history.songs.isEmpty)
        await library.close()
        await store.close()
        serverHasPlays()
        // The launch restores the session and loads the library.
        await launch()
        await eventually("no history") { app.listening.history.songs == ["t9": 3] }
    }

    func testAnAlbumWithNoCountedPlaysCountsOnce() {
        func album(_ id: String, _ artist: String) -> Album {
            Album(id: id, name: id, artists: [.init(id: "ar-\(artist)", name: artist, favorited: false)], releaseYear: 2020, createdAt: .now, favorited: false)
        }
        func recent(_ id: String, _ time: Double) -> RecentlyPlayed {
            .init(kind: .album, id: id, name: id, subtitle: "", artworks: [], lastPlayedAt: Date(timeIntervalSince1970: time))
        }
        let library = Dictionary(uniqueKeysWithValues: [album("x", "Burial"), album("y", variousArtists)].map { ($0.id, $0) })
        // "gone" isn't in the library's list.
        let a = ListeningRestore.Answers(recent: [recent("y", 30), recent("x", 20), recent("gone", 10)], mostPlayed: [album("z", "Calibre")])
        XCTAssertEqual(ListeningRestore.artists(a, albums: library), ["ar-Calibre", "ar-Burial"])
        let h = ListeningRestore.history(a, albums: library)
        XCTAssertEqual(h.albums, ["x": 1, "y": 1, "z": 1, "gone": 1])
        XCTAssertEqual(h.artists, ["ar-Calibre": 1, "ar-Burial": 1])
        XCTAssertEqual(h.albumPlayed, ["x": 20, "y": 30, "gone": 10])
        XCTAssertEqual(h.lastAlbum, "y")
    }
}
