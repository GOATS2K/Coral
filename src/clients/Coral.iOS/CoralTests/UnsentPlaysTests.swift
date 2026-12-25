import Foundation
import Synchronization
import XCTest
@testable import Coral

/// Task 520: a play the server didn't get is kept and sent later, once, and only for its own account.
@MainActor
final class UnsentPlaysTests: SignOutTestCase {
    // MARK: Helpers

    /// Only the plays fail. If everything did, the app would go offline and send them by itself when a probe answers.
    private var offline: FakeServer.Rule { { ["LogPlay", "UpdatePlay"].contains($0.operation) ? 0 : nil } }
    private var starts: [FakeServer.Sent] { server.sent.filter { $0.operation == "LogPlay" } }
    private var seconds: [FakeServer.Sent] { server.sent.filter { $0.operation == "UpdatePlay" } }

    private func item(_ n: Int, playlist: String? = nil, seedTrack: String? = nil, seedPlaylist: String? = nil) -> Components.Schemas.LogPlayRequest {
        .init(id: "id\(n)", trackId: "t\(n)", playedAt: Date(timeIntervalSinceNow: -3600 + Double(n)),
              playlistId: playlist, seedTrackId: seedTrack, seedPlaylistId: seedPlaylist)
    }

    /// Signs in, and puts plays in the list that couldn't be sent.
    private func keep(_ requests: Components.Schemas.LogPlayRequest..., heard: Int = 100) async throws {
        server.rule(offline)
        let before = starts.count
        try signIn()
        for r in requests { app.unsent.add(UnsentPlay(r, seconds: heard)) }
        await app.unsent.send(try XCTUnwrap(app.api))
        await eventually("not tried") { starts.count >= before + 2 }
        try await quiet()
        XCTAssertEqual(app.unsent.plays.count, requests.count)
        server.rule(nil)
    }

    /// Signing in sends too, and two failures can make the app offline until a probe answers, which sends again. All of that
    /// must have failed before the plays get through.
    private func quiet() async throws {
        var seen = 0
        while seen != starts.count || app.offline {
            seen = starts.count
            try await Task.sleep(for: .milliseconds(150))
        }
    }

    private func send() async throws { await app.unsent.send(try XCTUnwrap(app.api)) }

    private func rows() async -> [LibraryStore.SavedPlay] { await library.load().unsent }

    private func iso(_ d: Date?) -> String? { d?.formatted(.iso8601) }

    // MARK: Offline

    /// From the player to the server: the play goes out when the server is back.
    func testAPlayHeardOfflineIsSentWhenTheServerIsBack() async throws {
        try signIn()
        server.rule(offline)
        let before = Date()
        play(seconds: 5)
        player.handleForTesting(.pause(true))
        await eventually("not kept with its seconds") { app.unsent.plays.first?.seconds == 5 }
        try await quiet()
        let id = try XCTUnwrap(player.playId).hub
        let failed = starts.count
        let saved = await rows()
        XCTAssertEqual(saved.map(\.request.id), [id])
        XCTAssertEqual(saved.map(\.seconds), [5])
        let started = try XCTUnwrap(saved.first?.request.playedAt)
        XCTAssertLessThan(abs(started.timeIntervalSince(before)), 2)

        server.rule(nil)
        app.countRequestFailure(); app.countRequestFailure()
        XCTAssertTrue(app.offline)
        app.reachable()
        await eventually("not sent") { app.unsent.plays.isEmpty }
        XCTAssertEqual(starts.dropFirst(failed).map { $0.json["id"] }, [id])
        XCTAssertEqual(starts.last?.json["trackId"], "t1")
        XCTAssertEqual(seconds.last?.json["listenedSeconds"], "5")
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
    }

    func testEverythingIsKeptAndTheOldestGoesFirst() async throws {
        let plays = [item(1, playlist: "p1"), item(2, seedTrack: "s1"), item(3, seedPlaylist: "p2")]
        try await keep(plays[0], plays[1], plays[2])
        let failed = starts.count
        XCTAssertEqual(Set(starts.map { $0.json["id"] }), ["id1"], "went on with no network")
        try await send()
        let sent = starts.dropFirst(failed).map(\.json)
        XCTAssertEqual(sent.map { $0["id"] }, ["id1", "id2", "id3"])
        XCTAssertEqual(sent.map { $0["playedAt"] }, plays.map { iso($0.playedAt) })
        XCTAssertEqual(sent.map { $0["playlistId"] }, ["p1", nil, nil])
        XCTAssertEqual(sent.map { $0["seedTrackId"] }, [nil, "s1", nil])
        XCTAssertEqual(sent.map { $0["seedPlaylistId"] }, [nil, nil, "p2"])
        XCTAssertEqual(seconds.map { $0.json["listenedSeconds"] }, ["100", "100", "100"])
    }

    func testOnlyTheSecondsFail() async throws {
        try signIn()
        server.answer("UpdatePlay", 500)
        play(seconds: 5)
        player.handleForTesting(.pause(true))
        await eventually("seconds not tried") { seconds.count == 1 }
        await eventually("not kept") { app.unsent.plays.first?.seconds == 5 }
        server.answer("UpdatePlay", 204)
        try await send()
        XCTAssertEqual(starts.count, 1, "the start went twice")
        XCTAssertEqual(seconds.map { $0.json["listenedSeconds"] }, ["5", "5"])
        XCTAssertTrue(app.unsent.plays.isEmpty)
    }

    func testKeptPlaysAreSentAtTheNextLaunch() async throws {
        let first = item(1, playlist: "p1")
        try await keep(first, item(2))
        _ = await library.flush()
        let failed = starts.count
        await launch()
        await eventually("not sent") { starts.count == failed + 2 && app.unsent.plays.isEmpty }
        XCTAssertEqual(starts.dropFirst(failed).map { $0.json["id"] }, ["id1", "id2"])
        XCTAssertEqual(starts.dropFirst(failed).first?.json["playlistId"], "p1")
        XCTAssertEqual(starts.dropFirst(failed).first?.json["playedAt"], iso(first.playedAt))
    }

    // MARK: Once

    func testALostAnswerSendsTheSameIdAgain() async throws {
        try signIn()
        server.rule { $0.operation == "LogPlay" ? 0 : nil }
        play(seconds: 5)
        player.handleForTesting(.pause(true))
        await eventually("not tried") { app.unsent.plays.first?.seconds == 5 }
        server.rule(nil)
        try await send()
        XCTAssertGreaterThan(starts.count, 1)
        XCTAssertEqual(Set(starts.map { $0.json["id"] }).count, 1)
    }

    func testTwoSendsAtOnceSendAPlayOnce() async throws {
        try await keep(item(1))
        let failed = starts.count
        let api = try XCTUnwrap(app.api), list = app.unsent
        let a = Task { await list.send(api) }, b = Task { await list.send(api) }
        await a.value; await b.value
        XCTAssertEqual(starts.count, failed + 1)
        XCTAssertEqual(seconds.count, 1)
    }

    func testMoreIsHeardWhileItIsSent() async throws {
        try signIn()
        let p = UnsentPlay(item(1), seconds: 10)
        server.hold("UpdatePlay")
        app.unsent.add(p)
        let api = try XCTUnwrap(app.api), list = app.unsent
        let sending = Task { await list.send(api) }
        await eventually("seconds not tried") { seconds.count == 1 }
        p.seconds = 20
        list.add(p)
        server.release("UpdatePlay")
        await sending.value
        XCTAssertEqual(seconds.map { $0.json["listenedSeconds"] }, ["10", "20"])
        XCTAssertEqual(starts.count, 1)
        XCTAssertTrue(list.plays.isEmpty)
    }

    // MARK: Answers

    func testARefusedPlayIsDropped() async throws {
        for code in [404, 409, 400] {
            try await keep(item(1))
            server.answer("LogPlay", code)
            try await send()
            XCTAssertTrue(app.unsent.plays.isEmpty, "\(code)")
            let left = await rows()
            XCTAssertTrue(left.isEmpty, "\(code)")
            server.answer("LogPlay", 204)
        }
        XCTAssertTrue(seconds.isEmpty)
    }

    func testAServerErrorKeepsOnePlayAndSendsTheNext() async throws {
        try await keep(item(1), item(2))
        server.rule { $0.json["id"] == "id1" ? 500 : nil }
        try await send()
        XCTAssertEqual(app.unsent.plays.map(\.id), ["id1"])
        XCTAssertEqual(seconds.count, 1)
        let left = await rows()
        XCTAssertEqual(left.map(\.request.id), ["id1"])
    }

    // MARK: Start time

    func testAPlayThatStartsNowHasNoTime() async throws {
        try signIn()
        play()
        await eventually("not sent") { starts.count == 1 }
        XCTAssertNil(starts[0].json["playedAt"])
    }

    func testAStartInTheFutureIsSentAsNow() async throws {
        var r = item(1)
        r.playedAt = Date(timeIntervalSinceNow: 3600)
        try await keep(r)
        try await send()
        XCTAssertNil(starts.last?.json["playedAt"])
        XCTAssertTrue(app.unsent.plays.isEmpty)
    }

    /// The phone's clock is still fast, so only the server can tell.
    func testATimeTheServerRefusesIsSentAsNow() async throws {
        try await keep(item(1))
        let failed = starts.count
        server.rule { $0.json["playedAt"] != nil ? 400 : nil }
        try await send()
        XCTAssertEqual(starts.dropFirst(failed).map { $0.json["playedAt"] == nil }, [false, true])
        XCTAssertEqual(seconds.count, 1)
        XCTAssertTrue(app.unsent.plays.isEmpty)
    }

    // MARK: Accounts

    func testSignOutSendsThemFirst() async throws {
        try await keep(item(1), item(2))
        let failed = starts.count
        app.signOut()
        XCTAssertNil(app.api, "the sign-in page waited")
        XCTAssertTrue(app.unsent.plays.isEmpty)
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertEqual(starts.dropFirst(failed).map { $0.json["id"] }, ["id1", "id2"])
        XCTAssertEqual(seconds.count, 2)
        XCTAssertEqual(server.calls.last, "Logout")
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
    }

    func testWithNoAnswerTheyAreLostAndNobodyElseSendsThem() async throws {
        try await keep(item(1))
        server.rule(offline)
        app.signOut()
        await eventually("no logout") { server.calls.contains("Logout") }
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
        server.rule(nil)
        let failed = starts.count
        try signIn(id: Self.userB, name: "bo", token: "t2")
        try await send()
        XCTAssertEqual(starts.count, failed)
    }

    func testALateFailureStaysOutOfTheNextUsersList() async throws {
        try signIn()
        server.hold("LogPlay")
        play()
        await eventually("not tried") { starts.count == 1 }
        app.signOut()
        try signIn(id: Self.userB, name: "bo", token: "t2")
        server.rule(offline)
        server.release("LogPlay")
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertTrue(app.unsent.plays.isEmpty)
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
    }

    func testAfterA401TheSameAccountSendsThem() async throws {
        try await keep(item(1))
        app.sessionEnded()
        await eventually("no logout") { server.calls.contains("Logout") }
        XCTAssertEqual(app.unsent.plays.count, 1)
        let failed = starts.count
        try signIn(token: "t2")
        await eventually("not sent") { app.unsent.plays.isEmpty }
        XCTAssertEqual(starts.dropFirst(failed).map { $0.json["id"] }, ["id1"])
    }

    /// The server answers a play with a 401: it waits, with its last seconds.
    func testAPlayThatGetsA401IsKept() async throws {
        try signIn()
        server.answer("UpdatePlay", 401)
        server.answer("Refresh", 401)
        play(seconds: 5)
        player.handleForTesting(.pause(true))
        await eventually("still signed in") { app.api == nil }
        XCTAssertEqual(app.unsent.plays.map(\.seconds), [5])
        server.answer("UpdatePlay", 204)
        try signIn(token: "t2")
        await eventually("not sent") { app.unsent.plays.isEmpty }
        XCTAssertEqual(seconds.last?.json["listenedSeconds"], "5")
        XCTAssertEqual(starts.count, 1)
    }

    func testAfterA401AnotherAccountSendsNothing() async throws {
        try await keep(item(1))
        app.sessionEnded()
        await eventually("no logout") { server.calls.contains("Logout") }
        let failed = starts.count
        try signIn(id: Self.userB, name: "bo", token: "t2")
        try await send()
        XCTAssertEqual(starts.count, failed)
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
    }

    /// Sign out while the launch still loads the rows.
    func testSignOutDuringTheLaunchsLoad() async throws {
        try await keep(item(1))
        _ = await library.flush()
        let failed = starts.count
        await launch { self.app.signOut() }
        XCTAssertTrue(app.unsent.plays.isEmpty)
        let left = await rows()
        XCTAssertTrue(left.isEmpty)
        XCTAssertEqual(starts.count, failed)
    }
}
