import XCTest
@testable import Coral

/// Shuffle, Play and a row on the Tracks page: what they ask for, what plays, and which answers are dropped.
@MainActor
final class TrackShuffleTests: TracksTestCase {
    private var ids: [String] { player.queue.map(\.track.id) }
    private var playing: String? { player.current?.track.id }
    private var notice: String? { app.nav.queueNotice?.text }

    private func list(_ query: TrackQuery = .init(), rows: Int = 200) async -> TrackList {
        await app.library.show(query)
        while let l = app.library.list, l.tracks.count < rows, l.hasMore {
            app.library.more()
            await eventually("no more rows") { [self] in !app.library.loadingMore }
        }
        return app.library.list!
    }

    private func start(_ s: TrackShuffle.Start, _ list: TrackList) async {
        app.trackShuffle.start(s, from: list, player: player)
        await app.trackShuffle.running?.value
    }

    private func row(_ i: Int, _ list: TrackList) -> TrackShuffle.Start { .row(list.tracks[i], at: i) }

    // MARK: With the server

    func testShufflePlaysOneAnswerAndTurnsTheButtonOff() async {
        let list = await list()
        player.shuffle = true
        await start(.shuffle, list)
        XCTAssertEqual(server.tracksCalls.last, .init(operation: "Shuffle", limit: 500))
        XCTAssertEqual(Set(ids).count, 500)
        XCTAssertEqual(player.index, 0)
        XCTAssertFalse(player.shuffle)
        XCTAssertEqual(player.context, .tracks)
        let first = ids
        await start(.shuffle, list)
        XCTAssertNotEqual(ids, first)
    }

    func testShuffleWithTextSendsIt() async {
        await start(.shuffle, await list(.init(find: "Track 000")))
        XCTAssertEqual(server.tracksCalls.last, .init(operation: "Shuffle", find: "Track 000", limit: 500))
        XCTAssertEqual(Set(ids), Set((0..<10).map { "t\($0)" }))
    }

    func testARowPlaysTheRowsAroundIt() async {
        let list = await list(rows: 400)
        await start(row(350, list), list)
        XCTAssertEqual(server.tracksCalls.last?.offset, 250)
        XCTAssertEqual(server.tracksCalls.last?.limit, 600)
        XCTAssertEqual(ids, (250..<850).map { "t\($0)" })
        XCTAssertEqual(playing, "t350")
        // Near the start there is less before it.
        await start(row(3, list), list)
        XCTAssertEqual(server.tracksCalls.last?.limit, 503)
        XCTAssertEqual(ids, (0..<503).map { "t\($0)" })
        XCTAssertEqual(playing, "t3")
    }

    func testTheLastRowPlaysToTheEnd() async {
        server.setCount(150)
        let list = await list()
        await start(row(149, list), list)
        XCTAssertEqual(ids, (49..<150).map { "t\($0)" })
        XCTAssertEqual(playing, "t149")
    }

    func testARowKeepsTheShuffleButtonAndPlayTurnsItOff() async {
        let list = await list()
        player.shuffle = true
        await start(row(5, list), list)
        XCTAssertTrue(player.shuffle)
        XCTAssertEqual(player.index, 0)
        XCTAssertEqual(playing, "t5")
        XCTAssertEqual(ids.count, 505)
        XCTAssertNotEqual(ids, (0..<505).map { "t\($0)" })
        await start(.play, list)
        XCTAssertFalse(player.shuffle)
        XCTAssertEqual(ids, (0..<500).map { "t\($0)" })
    }

    /// The library lost tracks since the row was drawn: it is found by its id, or the rows on screen play.
    func testARowThatMovedStillPlays() async {
        let list = await list(rows: 400)
        server.setCount(380)
        await start(row(390, list), list)
        XCTAssertEqual(playing, "t390")
        XCTAssertEqual(ids.first, "t290")
    }

    /// As the web app (#466): nothing to shuffle changes nothing and says nothing.
    func testShuffleWithNothingToPlayDoesNothing() async {
        let list = await list()
        await start(.play, list)
        let before = player.queue.map(\.id)
        server.setCount(0)
        await start(.shuffle, list)
        XCTAssertEqual(player.queue.map(\.id), before)
        XCTAssertNil(notice)
        XCTAssertNil(app.nav.toast)
    }

    // MARK: Failures and late answers

    func testAFailureKeepsTheQueueAndSaysSo() async {
        let list = await list()
        await start(.play, list)
        let before = player.queue.map(\.id)
        server.fail("Shuffle")
        await start(.shuffle, list)
        XCTAssertEqual(notice, "Can’t shuffle. Try again.")
        XCTAssertEqual(app.nav.queueNotice?.cover, false)
        app.nav.queueNotice = nil
        app.reachable()
        server.fail("TrackPage")
        await start(row(4, list), list)
        XCTAssertEqual(notice, "Can’t play. Try again.")
        XCTAssertEqual(player.queue.map(\.id), before)
    }

    func testALateAnswerIsDroppedAfterOtherMusicStarted() async {
        let list = await list()
        server.hold("Shuffle")
        app.trackShuffle.start(.shuffle, from: list, player: player)
        await eventually("nothing asked") { [self] in server.tracksCalls.last?.operation == "Shuffle" }
        player.play(tracks: [LocalFallbackTests.track(1)], from: "Album")
        server.release("Shuffle")
        await app.trackShuffle.running?.value
        XCTAssertEqual(player.source, "Album")
    }

    func testOnlyTheLastTapPlays() async {
        let list = await list()
        server.hold("Shuffle")
        app.trackShuffle.start(.shuffle, from: list, player: player)
        let shuffle = app.trackShuffle.running
        await start(row(8, list), list)
        server.release("Shuffle")
        await shuffle?.value
        XCTAssertEqual(playing, "t8")
        XCTAssertEqual(ids.count, 508)
    }

    /// Task 488: an answer after Sign out plays nothing, also when someone signed in again. A failure says nothing.
    func testNothingStartsAfterSignOut() async throws {
        let list = await list()
        for (s, operation) in [(TrackShuffle.Start.shuffle, "Shuffle"), (.play, "TrackPage"), (row(2, list), "TrackPage")] {
            for again in [false, true] {
                for fails in [false, true] {
                    if app.api == nil { try signIn() }
                    server.hold(operation)
                    app.trackShuffle.start(s, from: list, player: player)
                    let calls = server.tracksCalls.count
                    await eventually("nothing asked") { [self] in server.tracksCalls.count > calls }
                    app.signOut()
                    if again { try signIn(token: "t2") }
                    server.fail(operation, fails)
                    server.release(operation)
                    await app.trackShuffle.running?.value
                    XCTAssertTrue(player.queue.isEmpty, "\(operation) played, signed in again: \(again)")
                    XCTAssertNil(app.nav.queueNotice)
                    server.fail(operation, false)
                }
            }
        }
    }

    // MARK: The downloaded list on screen

    private func downloadMany() -> [Track] {
        let all = (0..<700).map(TracksServer.track)
        download(all)
        return all
    }

    func testTheDownloadedListPlaysWithoutARequest() async {
        let all = downloadMany()
        server.hold("TrackPage")
        let load = Task { await app.library.show(.init()) }
        await eventually("no downloaded tracks") { [self] in app.library.list?.source == .downloaded }
        let list = app.library.list!
        // The server's list arrives: the row still plays from the list it was drawn from.
        server.release("TrackPage")
        await load.value
        XCTAssertEqual(app.library.list?.source, .server)
        let calls = server.tracksCalls.count
        await start(row(650, list), list)
        XCTAssertEqual(playing, "t650")
        XCTAssertEqual(ids, all[550..<700].map(\.id))
        await start(.play, list)
        XCTAssertEqual(ids, all[..<500].map(\.id))
        await start(.shuffle, list)
        XCTAssertEqual(Set(ids).count, 500)
        XCTAssertEqual(server.tracksCalls.count, calls, "a request was sent")
    }

    func testOfflineShuffleLeavesOutLongAndHiddenTracks() async {
        var long = TracksServer.track(1), edge = TracksServer.track(2)
        long.durationInSeconds = 1201; edge.durationInSeconds = 1200
        download([long, edge, TracksServer.track(3), TracksServer.track(4)])
        app.recommendations.sync(["t3"])
        await goOffline()
        await app.library.show(.init())
        await start(.shuffle, app.library.list!)
        XCTAssertEqual(Set(ids), ["t2", "t4"])
        // Only a long track is left: nothing changes and nothing is said.
        let before = player.queue.map(\.id)
        download([long])
        await app.library.downloadsChanged()
        await start(.shuffle, app.library.list!)
        XCTAssertEqual(player.queue.map(\.id), before)
        XCTAssertNil(app.nav.toast)
        download([long, edge, TracksServer.track(3), TracksServer.track(4)])
        // With text it plays exactly the matches.
        await app.library.show(.init(find: "Track"))
        await start(.shuffle, app.library.list!)
        XCTAssertEqual(Set(ids), ["t1", "t2", "t3", "t4"])
    }

    // MARK: Offline with the server's list on screen

    func testOfflineTheServersListPlaysDownloadedTracks() async {
        let list = await list()
        download([TracksServer.track(3), TracksServer.track(9), TracksServer.track(500)])
        await goOffline()
        let calls = server.tracksCalls.count
        await start(row(9, list), list)
        XCTAssertEqual(ids, ["t3", "t9", "t500"])
        XCTAssertEqual(playing, "t9")
        // Not on the phone: the banner, and the queue stays. The first row too.
        for i in [0, 5] {
            app.nav.toast = nil
            await start(row(i, list), list)
            XCTAssertEqual(app.nav.toast?.title, list.tracks[i].title)
            XCTAssertEqual(app.nav.toast?.suffix, " isn’t downloaded")
            XCTAssertEqual(playing, "t9")
        }
        await start(.play, list)
        XCTAssertEqual(playing, "t3")
        await start(.shuffle, list)
        XCTAssertEqual(Set(ids), ["t3", "t9", "t500"])
        XCTAssertEqual(server.tracksCalls.count, calls, "a request was sent")
        XCTAssertNil(notice)
    }

    func testOfflineWithNothingDownloadedSaysSo() async {
        let list = await list()
        await goOffline()
        await start(.shuffle, list)
        XCTAssertTrue(ids.isEmpty)
        XCTAssertEqual(app.nav.toast?.title, "Nothing here is downloaded")
    }

    /// The phone goes offline while the request is on its way.
    func testARequestThatFailsOfflinePlaysDownloadedTracks() async {
        let list = await list()
        download([TracksServer.track(3), TracksServer.track(9)])
        server.hold("TrackPage")
        app.trackShuffle.start(row(9, list), from: list, player: player)
        await eventually("nothing asked") { [self] in server.tracksCalls.last?.limit == 509 }
        await goOffline()
        server.release("TrackPage")
        await app.trackShuffle.running?.value
        XCTAssertEqual(playing, "t9")
        XCTAssertEqual(ids, ["t3", "t9"])
        XCTAssertNil(notice)
    }
}
