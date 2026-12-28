import XCTest
@testable import Coral

/// Task 561: the queue follows when the playlist it plays is reordered. Entry n ("e1", …) holds track n unless a test
/// says otherwise.
@MainActor
final class PlaylistQueueOrderTests: XCTestCase {
    private struct SaveFailed: Error {}

    private var player: Player!
    private var app: AppModel!
    private var playlists: Playlists!
    private var remote: RemoteControl!
    private var autoplay = true
    private var mpvBefore = 0

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        app = AppModel(store: nil)
        player = Player(silentOutput: FakeSilentOutput())
        app.player = player
        playlists = Playlists(store: nil)
        playlists.app = app
        autoplay = player.autoplay
    }

    override func tearDown() async throws {
        player.remote = nil
        player.shuffle = false
        player.repeatMode = .off
        player.autoplay = autoplay
        player = nil; app = nil; playlists = nil; remote = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    // MARK: Helpers

    private func track(_ n: Int) -> Track { LocalFallbackTests.track(n) }

    private func entries(_ tracks: [Int]) -> [PlaylistTrack] {
        tracks.enumerated().map { PlaylistTrack(id: "e\($0 + 1)", position: Int32($0), addedAt: Date(timeIntervalSince1970: 0), track: track($1)) }
    }

    private func playlist(_ entries: [PlaylistTrack]) -> Playlist {
        Playlist(id: "p", name: "P", description: "", trackCount: Int32(entries.count), durationInSeconds: 0, artworks: [],
                 createdAt: Date(timeIntervalSince1970: 0), updatedAt: Date(timeIntervalSince1970: 0), tracks: entries)
    }

    /// Plays the playlist from the track at `start`.
    private func start(_ tracks: [Int], at start: Int = 0, context: PlaybackContext = .playlist("p"), entryIds: Bool = true) {
        let all = entries(tracks)
        playlists.design(playlist(all))
        player.play(tracks: all.map(\.track), at: start, from: "P", playlist: context.kind == .playlist ? context.id : nil,
                    entries: entryIds ? all.map(\.id) : nil, context: context)
    }

    private var page: [String] { playlists.details["p"]!.tracks.map(\.id) }
    private var queue: [String] { player.queue.map(\.track.id) }

    /// The playlist after a move, without the server.
    private func reorder(_ from: Int, to: Int) {
        let old = playlists.details["p"]!
        var new = old
        new.tracks.insert(new.tracks.remove(at: from), at: to)
        for i in new.tracks.indices { new.tracks[i].position = Int32(i) }
        playlists.design(new)
        _ = player.follow(playlist: "p", from: old.tracks, to: new.tracks)
    }

    // MARK: A track of the playlist plays

    func testAMoveBelowThePlayingTrack() {
        start([1, 2, 3, 4], at: 1)
        reorder(3, to: 2)
        XCTAssertEqual(queue, ["t1", "t2", "t4", "t3"])
        XCTAssertEqual(player.index, 1)
    }

    func testMovesAcrossThePlayingTrack() {
        start([1, 2, 3, 4], at: 1)
        reorder(3, to: 0)
        XCTAssertEqual(queue, ["t4", "t1", "t2", "t3"])
        XCTAssertEqual(player.current?.track.id, "t2")
        // A heard track dragged below plays again.
        reorder(1, to: 3)
        XCTAssertEqual(queue, ["t4", "t2", "t3", "t1"])
        XCTAssertEqual(player.index, 1)
    }

    func testThePlayingTrackItselfMoves() {
        start([1, 2, 3, 4], at: 1)
        let playing = player.current?.id, starts = player.starts, loadedAt = player.loadedAt
        player.position = 42
        reorder(1, to: 3)
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
        XCTAssertEqual(player.index, 3)
        XCTAssertEqual(player.current?.id, playing)
        XCTAssertEqual(player.position, 42)
        XCTAssertFalse(player.paused)
        XCTAssertEqual(player.starts, starts)
        XCTAssertEqual(player.loadedAt, loadedAt, "not loaded again")
    }

    func testAddedTracksKeepTheirPlace() {
        start([1, 2, 3, 4], at: 1)
        player.playNext(track(8))
        player.enqueue(track(9))
        reorder(0, to: 3)
        XCTAssertEqual(queue, ["t2", "t8", "t3", "t4", "t1", "t9"])
        reorder(1, to: 0)
        XCTAssertEqual(queue, ["t3", "t2", "t8", "t4", "t1", "t9"])
    }

    func testAnAddedTrackInBetweenKeepsItsDistance() {
        start([1, 2, 3, 4])
        player.enqueue(track(9))
        player.move(fromOffsets: [4], toOffset: 2)
        XCTAssertEqual(queue, ["t1", "t2", "t9", "t3", "t4"])
        reorder(3, to: 1)
        XCTAssertEqual(queue, ["t1", "t4", "t9", "t2", "t3"])
    }

    /// Added while the last track plays, it was next. It still is when the playing row moves up.
    func testATrackAddedOnTheLastTrackStaysNext() {
        start([1, 2, 3], at: 2)
        player.enqueue(track(9))
        reorder(2, to: 0)
        XCTAssertEqual(queue, ["t3", "t9", "t1", "t2"])
        XCTAssertEqual(player.index, 0)
    }

    func testThePlaylistWinsOverAQueueReorderedByHand() {
        start([1, 2, 3, 4])
        player.move(fromOffsets: [3], toOffset: 1)
        reorder(1, to: 2)
        XCTAssertEqual(queue, ["t1", "t3", "t2", "t4"])
    }

    func testARemovedTrackStaysOut() {
        start([1, 2, 3, 4])
        player.remove(atOffsets: [2])
        reorder(3, to: 1)
        XCTAssertEqual(queue, ["t1", "t4", "t2"])
    }

    // MARK: Autoplay and More like this

    /// Autoplay's track was lined up after the last track. The playlist's tracks come before it.
    func testAutoplaysTrackComesAfterThePlaylist() {
        player.autoplay = true
        start([1, 2, 3], at: 2)
        player.setRecommendationsForTesting([track(9)])
        player.lineUpAuto()
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t9"])
        reorder(2, to: 0)
        XCTAssertEqual(queue, ["t3", "t1", "t2"])
        // The playing track is the last one again: it is lined up again.
        reorder(0, to: 2)
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t9"])
        XCTAssertTrue(player.queue.last!.auto)
    }

    func testPlayedTracksStayPlayedWhileAnAddedTrackPlays() {
        start([1, 2, 3])
        player.playNext(track(9))
        player.jump(to: 1)
        reorder(0, to: 2)
        XCTAssertEqual(queue, ["t1", "t9", "t2", "t3"])
        reorder(1, to: 0)
        XCTAssertEqual(queue, ["t1", "t9", "t3", "t2"])
        XCTAssertEqual(player.current?.track.id, "t9")
    }

    func testNothingIsQueuedAgainAfterThePlaylistEnded() {
        start([1, 2, 3], at: 2)
        player.setRecommendationsForTesting([track(8)])
        player.playRecommendation(track(9))
        let before = player.queue.map(\.id)
        reorder(2, to: 0)
        XCTAssertEqual(player.queue.map(\.id), before)
        XCTAssertEqual(player.current?.track.id, "t9")
    }

    // MARK: Shuffle

    func testShuffledTheQueueStaysAndShuffleOffGivesTheNewOrder() {
        player.shuffle = true
        start([1, 2, 3, 4, 5], at: 2)
        let before = player.queue.map(\.id)
        reorder(4, to: 0)
        XCTAssertEqual(player.queue.map(\.id), before)
        player.shuffle = false
        XCTAssertEqual(queue, ["t5", "t1", "t2", "t3", "t4"])
        XCTAssertEqual(player.current?.track.id, "t3")
    }

    /// The whole saved order follows while an added track or a More like this track plays.
    func testShuffledTheWholeOrderFollowsWhileAnotherTrackPlays() {
        start([1, 2, 3])
        player.playNext(track(9))
        player.jump(to: 1)
        player.shuffle = true
        let before = player.queue.map(\.id)
        reorder(0, to: 2)
        XCTAssertEqual(player.queue.map(\.id), before)
        player.shuffle = false
        XCTAssertEqual(queue, ["t2", "t9", "t3", "t1"])

        player.shuffle = true
        start([1, 2, 3])
        player.playRecommendation(track(9))
        reorder(2, to: 0)
        player.shuffle = false
        XCTAssertEqual(queue.filter { $0 != "t9" }, ["t3", "t1", "t2"])
    }

    // MARK: The same track twice

    func testTheRightCopyMoves() {
        for entryIds in [true, false] {
            // Entries e1 and e3 hold track 1. e3 plays.
            start([1, 2, 1, 3], at: 2, entryIds: entryIds)
            let ids = player.queue.map(\.id)
            reorder(0, to: 3)
            XCTAssertEqual(player.queue.map(\.id), [ids[1], ids[2], ids[3], ids[0]], "entry ids: \(entryIds)")
            XCTAssertEqual(player.index, 1)
            XCTAssertEqual(player.queue.map(\.entry), ["e2", "e3", "e4", "e1"])
            reorder(1, to: 0)
            XCTAssertEqual(player.queue.map(\.id), [ids[2], ids[1], ids[3], ids[0]], "entry ids: \(entryIds)")
        }
    }

    /// The queue left out a copy: the entry says which one is there.
    func testACopyThatIsNotInTheQueue() {
        start([1, 2, 1, 3], at: 1)
        player.remove(atOffsets: [0])
        XCTAssertEqual(queue, ["t2", "t1", "t3"])
        reorder(0, to: 3)
        XCTAssertEqual(queue, ["t2", "t1", "t3"], "the copy that moved is not in the queue")
        reorder(1, to: 2)
        XCTAssertEqual(queue, ["t2", "t3", "t1"])
    }

    // MARK: Other queues

    func testOtherQueuesStay() {
        for context: PlaybackContext in [.playlist("other"), .album("a"), .radio("t1")] {
            start([1, 2, 3], context: context)
            reorder(2, to: 1)
            XCTAssertEqual(queue, ["t1", "t2", "t3"], "\(context)")
        }
    }

    // MARK: Another device plays

    /// The hub's queue of `tracks`: item n plays the playlist's track n. `auto` ones are autoplay's.
    private func hubQueue(_ tracks: [Int], auto: Set<Int> = [], revision: Int64 = 1) -> HubQueue {
        HubQueue(queueRevision: revision, items: tracks.map {
            HubItem(itemId: Self.item($0), trackId: "t\($0)", auto: auto.contains($0), playlistId: auto.contains($0) ? nil : "p", track: track($0))
        })
    }
    private static func item(_ n: Int) -> String { String(format: "00000000-0000-0000-0000-%012d", n) }

    private func hubState(_ revision: Int64, playing n: Int, shuffle: Bool = false, interlude: HubItem? = nil) -> HubState {
        HubState(revision: revision, activeDeviceId: "studio", queueRevision: 1, currentItemId: Self.item(n), interlude: interlude,
                 isPlaying: true, positionMs: 61_000, updatedAt: Date(), serverTime: Date(), shuffle: shuffle, unshuffledOrder: nil,
                 repeat: .Off, autoplay: false, volume: nil, context: HubContext(kind: .Playlist, id: "p"))
    }

    /// Studio Mac plays track `n` of the playlist 1, 2, 3, 4. Gives the commands sent there.
    private func mirror(playing n: Int, shuffle: Bool = false, auto: Int? = nil, interlude: HubItem? = nil) -> RemoteFixture.SentCommands {
        let sent = RemoteFixture.SentCommands()
        remote = RemoteControl(player: player)
        remote.commandSent = { sent.all.append($0) }
        playlists.design(playlist(entries([1, 2, 3, 4])))
        remote.devicesChanged([RemoteFixture.studio])
        remote.queueChanged(hubQueue([1, 2, 3, 4] + (auto.map { [$0] } ?? []), auto: Set([auto].compactMap { $0 })))
        remote.stateChanged(hubState(1, playing: n, shuffle: shuffle, interlude: interlude))
        XCTAssertTrue(player.isRemote)
        return sent
    }

    /// Each command as "item>after". Only Moves may be sent.
    private func moves(_ sent: RemoteFixture.SentCommands) -> [String] {
        sent.all.map { c in
            XCTAssertEqual(c.kind, .Move)
            let n = { (id: String?) in id.flatMap { id in (1...9).first { Self.item($0) == id } }.map(String.init) ?? "top" }
            return "\(n(c.itemId))>\(n(c.afterItemId))"
        }
    }

    func testRemoteATrackMovesDown() {
        let sent = mirror(playing: 1)
        reorder(1, to: 3)
        XCTAssertEqual(moves(sent), ["2>4"])
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
        XCTAssertTrue(player.isRemote)
        XCTAssertFalse(player.paused)
    }

    func testRemoteATrackMovesUp() {
        let sent = mirror(playing: 1)
        reorder(3, to: 1)
        XCTAssertEqual(moves(sent), ["4>1"])
        reorder(3, to: 0)
        XCTAssertEqual(moves(sent), ["4>1", "3>top"])
        XCTAssertEqual(queue, ["t3", "t1", "t4", "t2"])
        XCTAssertEqual(player.current?.track.id, "t1")
    }

    func testRemoteThePlayingTrackMoves() {
        let sent = mirror(playing: 2)
        reorder(1, to: 3)
        XCTAssertEqual(moves(sent), ["2>4"])
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
        XCTAssertEqual(player.index, 3)
    }

    /// The second move counts from the first, also when a state comes before the player's new queue.
    func testRemoteTwoQuickMoves() {
        let sent = mirror(playing: 1)
        reorder(3, to: 1)
        remote.stateChanged(hubState(2, playing: 1))
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
        reorder(3, to: 1)
        XCTAssertEqual(moves(sent), ["4>1", "3>1"])
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
        remote.queueChanged(hubQueue([1, 3, 4, 2], revision: 2))
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
    }

    func testRemoteAutoplaysTrackIsNeverNamed() {
        let sent = mirror(playing: 4, auto: 9)
        reorder(3, to: 0)
        XCTAssertEqual(moves(sent), ["4>top"])
        XCTAssertEqual(queue, ["t4", "t1", "t2", "t3", "t9"])
    }

    /// A More like this track that plays between two tracks isn't in the player's queue. The web reports it as not auto.
    func testRemoteAnInterludeIsNeverNamed() {
        let sent = mirror(playing: 1, interlude: HubItem(itemId: Self.item(9), trackId: "t9", auto: false, playlistId: nil, track: track(9)))
        XCTAssertEqual(player.current?.track.id, "t9")
        reorder(3, to: 1)
        XCTAssertEqual(moves(sent), ["4>1"])
        XCTAssertEqual(queue, ["t1", "t9", "t4", "t2", "t3"])
    }

    func testRemoteShuffledNothingIsSent() {
        let sent = mirror(playing: 1, shuffle: true)
        reorder(3, to: 1)
        XCTAssertEqual(moves(sent), [])
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t4"])
    }

    func testRemoteAFailedSaveMovesItBack() async {
        let sent = mirror(playing: 1)
        let server = Server()
        let saving = await move(3, to: 1, server)
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await saving.value
        XCTAssertEqual(moves(sent), ["4>1", "4>3"])
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t4"])
        XCTAssertEqual(page, ["e1", "e2", "e3", "e4"])
    }

    // MARK: Saving

    /// Holds each save until the test answers it.
    @MainActor
    private final class Server {
        private(set) var saves = 0
        private var held: [CheckedContinuation<Playlist, any Error>] = []
        func save() async throws -> Playlist {
            saves += 1
            return try await withCheckedThrowingContinuation { held.append($0) }
        }
        func answer(_ r: Result<Playlist, any Error>) { held.removeFirst().resume(with: r) }
    }

    /// Moves the entry at `from` as the page does. Returns when the page shows it.
    private func move(_ from: Int, to: Int, _ server: Server, reload: Playlist? = nil) async -> Task<Void, Never> {
        let e = playlists.details["p"]!.tracks[from], before = page
        let t = Task { await playlists.move(e, in: "p", to: to, save: server.save, reload: { reload }) }
        await eventually("the page shows the move") { self.page != before }
        return t
    }

    private func eventually(_ what: String, line: UInt = #line, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(5)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(5)) }
        XCTAssertTrue(condition(), what, line: line)
    }

    private func sent(_ order: [Int]) -> Playlist {
        let all = entries([1, 2, 3, 4])
        return playlist(order.enumerated().map { i, n in
            var e = all[n - 1]
            e.position = Int32(i)
            return e
        })
    }

    func testAMoveShowsAtOnceAndSaves() async {
        start([1, 2, 3, 4])
        let server = Server()
        let saving = await move(3, to: 1, server)
        XCTAssertEqual(page, ["e1", "e4", "e2", "e3"])
        XCTAssertEqual(playlists.details["p"]?.tracks.map(\.position), [0, 1, 2, 3])
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
        await eventually("sent") { server.saves == 1 }
        server.answer(.success(sent([1, 4, 2, 3])))
        await saving.value
        XCTAssertEqual(page, ["e1", "e4", "e2", "e3"])
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
    }

    /// The second move waits for the first, whose answer doesn't undo it on the page.
    func testTwoQuickMoves() async {
        start([1, 2, 3, 4])
        let server = Server()
        let first = await move(3, to: 1, server), second = await move(3, to: 1, server)
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
        await eventually("sent") { server.saves == 1 }
        server.answer(.success(sent([1, 4, 2, 3])))
        await first.value
        XCTAssertEqual(page, ["e1", "e3", "e4", "e2"])
        await eventually("sent") { server.saves == 2 }
        server.answer(.success(sent([1, 3, 4, 2])))
        await second.value
        XCTAssertEqual(page, ["e1", "e3", "e4", "e2"])
        XCTAssertEqual(queue, ["t1", "t3", "t4", "t2"])
    }

    /// The queue gets back its own order (here one made by hand), also when the next track has started.
    func testAFailedSavePutsBothBack() async {
        start([1, 2, 3, 4])
        player.move(fromOffsets: [2], toOffset: 1)
        let before = player.queue.map(\.id)
        let server = Server()
        let saving = await move(3, to: 1, server)
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
        player.next()
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await saving.value
        XCTAssertEqual(page, ["e1", "e2", "e3", "e4"])
        XCTAssertEqual(player.queue.map(\.id), before)
        XCTAssertEqual(player.current?.track.id, "t4")
        XCTAssertEqual(app.nav.toast?.title, "Couldn’t move \(track(4).title)")
    }

    /// The first move is saved and stays. The one waiting behind the failed one is never sent.
    func testAFailureDropsTheMovesBehindIt() async {
        start([1, 2, 3, 4])
        let server = Server()
        let first = await move(3, to: 1, server), second = await move(3, to: 1, server), third = await move(3, to: 1, server)
        await eventually("sent") { server.saves == 1 }
        server.answer(.success(sent([1, 4, 2, 3])))
        await eventually("sent") { server.saves == 2 }
        server.answer(.failure(SaveFailed()))
        await first.value; await second.value; await third.value
        XCTAssertEqual(server.saves, 2)
        XCTAssertEqual(page, ["e1", "e4", "e2", "e3"])
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
    }

    /// The user changed the queue while it saved: the change stays, the playlist's tracks take the old order.
    func testAFailureAfterTheQueueChanged() async {
        start([1, 2, 3, 4])
        let server = Server()
        let saving = await move(3, to: 1, server)
        player.playNext(track(9))
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await saving.value
        XCTAssertEqual(queue, ["t1", "t9", "t2", "t3", "t4"])
    }

    /// Two moves with `edit` between them. The first save fails.
    private func failAfterAnEditBetweenTwoMoves(_ edit: () -> Void) async {
        start([1, 2, 3, 4])
        let server = Server()
        let first = await move(3, to: 1, server)
        edit()
        let second = await move(3, to: 1, server)
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await first.value; await second.value
        XCTAssertEqual(page, ["e1", "e2", "e3", "e4"])
    }

    func testAnAddedTrackBetweenTwoMovesStaysAfterAFailure() async {
        await failAfterAnEditBetweenTwoMoves {
            player.playNext(track(9))
            player.jump(to: 1)
        }
        XCTAssertEqual(queue, ["t1", "t9", "t2", "t3", "t4"])
        XCTAssertEqual(player.current?.track.id, "t9")
    }

    func testThePlaylistStartedAgainBetweenTwoMovesStaysAfterAFailure() async {
        await failAfterAnEditBetweenTwoMoves {
            let now = playlists.details["p"]!.tracks
            player.play(tracks: now.map(\.track), from: "P", playlist: "p", entries: now.map(\.id), context: .playlist("p"))
        }
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t4"])
        XCTAssertEqual(player.index, 0)
    }

    func testShuffleTurnedOnBetweenTwoMovesStaysAfterAFailure() async {
        var shuffled: [UUID] = []
        await failAfterAnEditBetweenTwoMoves {
            player.shuffle = true
            shuffled = player.queue.map(\.id)
        }
        XCTAssertEqual(player.queue.map(\.id), shuffled)
        player.shuffle = false
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t4"])
    }

    /// The change came before the move that failed: the queue goes back to it exactly.
    func testAnEditBeforeTheFailedMoveIsKept() async {
        start([1, 2, 3, 4])
        let server = Server()
        let first = await move(3, to: 1, server)
        player.move(fromOffsets: [3], toOffset: 1)
        let before = player.queue.map(\.id)
        let second = await move(3, to: 1, server)
        await eventually("sent") { server.saves == 1 }
        server.answer(.success(sent([1, 4, 2, 3])))
        await eventually("sent") { server.saves == 2 }
        server.answer(.failure(SaveFailed()))
        await first.value; await second.value
        XCTAssertEqual(player.queue.map(\.id), before)
    }

    func testAFailedSavePutsTheShuffledOrderBack() async {
        player.shuffle = true
        start([1, 2, 3, 4])
        let server = Server()
        let saving = await move(3, to: 1, server)
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await saving.value
        player.shuffle = false
        XCTAssertEqual(queue, ["t1", "t2", "t3", "t4"])
    }

    /// The answer was lost but the server has the move: the queue takes the order the page then loads.
    func testTheServersOrderCountsAfterAFailure() async {
        start([1, 2, 3, 4])
        let server = Server()
        let saving = await move(3, to: 1, server, reload: sent([1, 4, 2, 3]))
        await eventually("sent") { server.saves == 1 }
        server.answer(.failure(SaveFailed()))
        await saving.value
        XCTAssertEqual(queue, ["t1", "t4", "t2", "t3"])
    }
}
