import XCTest
@testable import Coral

/// Task 372: every play on this iPhone is logged with its own id, and the seconds really heard are reported at the
/// threshold, on pause, when the track ends and when the user leaves it. mpv's events are fed by hand.
@MainActor
final class PlayReportTests: XCTestCase {
    private var player: Player!
    private var mpvBefore = 0
    private var sink: FakeSink!

    @MainActor
    final class FakeSink: PlaySink {
        enum Call: Equatable {
            case log(UUID, track: String)
            case update(UUID, Int)
        }
        var calls: [Call] = []
        var logWorks = true

        func log(id: UUID, item: QueueItem) async -> Bool {
            calls.append(.log(id, track: item.track.id))
            return logWorks
        }

        func update(id: UUID, seconds: Int) async { calls.append(.update(id, seconds)) }

        var logged: [UUID] { calls.compactMap { if case .log(let id, _) = $0 { id } else { nil } } }
        var updates: [Call] { calls.filter { if case .update = $0 { true } else { false } } }
    }

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        // No AppModel: with no stream link nothing loads in mpv, and the plays go to the fake sink.
        player = Player()
        sink = FakeSink()
        let sink = sink!
        player.playSink = { sink }
        // mpv's first property events (pause, time-pos 0) arrive on the main queue; let them pass first.
        try await Task.sleep(for: .milliseconds(200))
    }

    override func tearDown() async throws {
        player.repeatMode = .off
        player.shuffle = false
        player = nil
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    private static func track(_ n: Int, seconds: Int = 200) -> Track {
        Track(id: "t\(n)", title: "Track \(n)", durationInSeconds: Int32(seconds), trackNumber: Int32(n), discNumber: 1,
              sortIndex: Int32(n - 1), album: .init(id: "a1", name: "Album"), artists: [], genres: [], favorited: false,
              format: .init(sampleRate: 44100, bitrate: 1000))
    }

    private func start(_ tracks: [Track], at i: Int = 0) {
        player.autoplay = false
        player.play(tracks: tracks, at: i, from: "Test")
        player.handleForTesting(.pause(false))
    }

    /// mpv's positions from `from` to `to`, a quarter second apart, as it reports them while audio plays.
    private func play(_ from: Double, _ to: Double) {
        for t in stride(from: from, through: to + 1e-9, by: 0.25) { player.handleForTesting(.timePos(t)) }
    }

    /// Lets the reports' tasks run.
    private func settle() async throws { try await Task.sleep(for: .milliseconds(150)) }

    // MARK: ListenedClock

    func testClockAddsOnlySmallForwardSteps() {
        var c = ListenedClock()
        c.heard(0); c.heard(1); c.heard(2.5)
        XCTAssertEqual(c.seconds, 2)
        c.heard(60)  // a jump no reset caught
        c.heard(59)  // back
        XCTAssertEqual(c.seconds, 2)
        c.heard(60)
        XCTAssertEqual(c.seconds, 3)
        c.jumped()
        c.heard(100)
        XCTAssertEqual(c.seconds, 3)
        XCTAssertFalse(c.flowing)
    }

    func testThreshold() {
        XCTAssertEqual(PlayReport.threshold(200), 100)
        XCTAssertEqual(PlayReport.threshold(181), 91)
        XCTAssertEqual(PlayReport.threshold(600), 240)
        XCTAssertEqual(PlayReport.threshold(0), 0)
    }

    // MARK: Background work

    func testBackgroundWorkEndsItsTaskOnceWhenItFinishes() async {
        var ended: [UIBackgroundTaskIdentifier] = []
        let id = UIBackgroundTaskIdentifier(rawValue: 7)
        let result = await BackgroundWork.run("test", begin: { _, _ in id }, end: { ended.append($0) }) { 42 }
        XCTAssertEqual(result, 42)
        XCTAssertEqual(ended, [id])
    }

    func testBackgroundWorkIsCancelledAndEndsWhenTheTimeRunsOut() async {
        var ended: [UIBackgroundTaskIdentifier] = []
        var expire: (@MainActor () -> Void)?
        let id = UIBackgroundTaskIdentifier(rawValue: 8)
        let result = await BackgroundWork.run("test", begin: { _, handler in expire = handler; return id },
                                              end: { ended.append($0) }) {
            // A request that hangs until it is cancelled.
            Task { @MainActor in expire?() }
            do { try await Task.sleep(for: .seconds(60)); return "done" } catch { return "cancelled" }
        }
        XCTAssertEqual(result, "cancelled")
        XCTAssertEqual(ended, [id])  // ended by the handler, and not again when the work returned
    }

    // MARK: The player

    func testPausesAddNothing() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 10.25)                       // 10 s heard (0 and 0.25 are starting points)
        player.handleForTesting(.pause(true))
        for _ in 0..<20 { player.handleForTesting(.timePos(10.25)) }  // paused: the position stands still
        player.handleForTesting(.pause(false))
        play(10.5, 15.25)
        player.next()
        try await settle()
        let a = sink.logged[0], b = sink.logged[1]
        XCTAssertEqual(sink.calls, [.log(a, track: "t1"), .update(a, 10), .update(a, 15), .log(b, track: "t2")])
        XCTAssertNotEqual(a, b)
    }

    func testSeeksForwardAndBackAddNothing() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 5.25)                        // 5 s
        player.seek(to: 65)
        play(65, 70.25)                      // 65 and 65.25 start it again: 5 s
        player.seek(to: 0)
        play(0, 20.25)                       // 20 s
        player.next()
        try await settle()
        XCTAssertEqual(sink.updates, [.update(sink.logged[0], 30)])
    }

    func testASkipAfterThreeSeconds() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 3.25)
        player.next()
        try await settle()
        let a = sink.logged[0], b = sink.logged[1]
        XCTAssertEqual(sink.calls, [.log(a, track: "t1"), .update(a, 3), .log(b, track: "t2")])
        XCTAssertEqual(player.playId, b)
    }

    func testTheThresholdIsReportedOnceWhileItPlays() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 100.25)
        try await settle()
        let a = sink.logged[0]
        XCTAssertEqual(sink.updates, [.update(a, 100)])
        play(100.5, 120.25)
        try await settle()
        XCTAssertEqual(sink.updates, [.update(a, 100)])
        player.next()
        try await settle()
        XCTAssertEqual(sink.updates, [.update(a, 100), .update(a, 120)])
    }

    func testRepeatOneMakesEachTimeRoundItsOwnPlay() async throws {
        start([Self.track(1, seconds: 20), Self.track(2)])
        player.repeatMode = .one
        play(0, 19.75)                       // 19.5 s: counts at 10
        play(0.1, 5.1)                       // mpv looped the file: a new play, 5 s
        play(0.05, 0.05)                     // a drop back from mid-track is no loop
        player.next()                        // Next still moves on under repeat one
        try await settle()
        let ids = sink.logged
        XCTAssertEqual(ids.count, 3)
        XCTAssertEqual(Set(ids).count, 3)
        XCTAssertEqual(sink.calls, [.log(ids[0], track: "t1"), .update(ids[0], 10), .update(ids[0], 19),
                                    .log(ids[1], track: "t1"), .update(ids[1], 5), .log(ids[2], track: "t2")])
    }

    func testASeekBackUnderRepeatOneIsNoLoop() async throws {
        start([Self.track(1, seconds: 20)])
        player.repeatMode = .one
        play(0, 19.75)
        player.seek(to: 0)
        play(0, 3.25)
        try await settle()
        XCTAssertEqual(sink.logged.count, 1)
    }

    func testTheSameTrackTwiceAndPreviousGetNewIds() async throws {
        start([Self.track(1), Self.track(1), Self.track(2)])
        play(0, 4.25)
        player.next()                        // the same track again
        play(0, 2.25)
        player.next()
        play(0, 1.25)
        player.previous()                    // back to a track that was left
        try await settle()
        XCTAssertEqual(sink.calls.compactMap { if case .log(_, let t) = $0 { t } else { nil } }, ["t1", "t1", "t2", "t1"])
        XCTAssertEqual(Set(sink.logged).count, 4)
        XCTAssertEqual(sink.updates.map { if case .update(_, let s) = $0 { s } else { -1 } }, [4, 2, 1])
    }

    func testAGaplessChangeEndsThePlayAndStartsTheNext() async throws {
        start([Self.track(1), Self.track(2)])
        player.setLoadedForTesting([0, 1])
        play(0, 50.25)
        player.handleForTesting(.playlistPos(1))
        play(0, 2.25)
        player.handleForTesting(.pause(true))
        try await settle()
        let a = sink.logged[0], b = sink.logged[1]
        XCTAssertEqual(sink.calls, [.log(a, track: "t1"), .update(a, 50), .log(b, track: "t2"), .update(b, 2)])
        XCTAssertEqual(player.index, 1)
    }

    func testTheEndOfTheQueueReportsTheLastPlay() async throws {
        start([Self.track(1)])
        play(0, 30.25)
        player.handleForTesting(.fileLoaded)
        player.handleForTesting(.idle(true))
        try await settle()
        XCTAssertEqual(sink.updates, [.update(sink.logged[0], 30)])
        XCTAssertNil(player.playId)
        // Play again from the end: a new play.
        player.toggle()
        try await settle()
        XCTAssertEqual(sink.logged.count, 2)
    }

    func testATrackThatCannotPlayReportsWhatWasHeard() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 6.25)
        player.handleForTesting(.endFile(error: "broken"))
        try await settle()
        XCTAssertEqual(sink.updates, [.update(sink.logged[0], 6)])
        XCTAssertNil(player.playId)
    }

    // MARK: Mixes

    func testAMixStartedFromATuneIsOnePlayOfTheMix() async throws {
        let app = AppModel(store: nil)
        player.app = app; app.player = player
        app.tracklists.design(MixDesign.mix(of: MixDesign.track("t1", "Mix", seconds: 600), tunes: [MixDesign.tune(0, "One"), MixDesign.tune(100, "Two"), MixDesign.tune(200, "Three")]))
        player.playSink = { [sink] in sink }
        player.autoplay = false
        player.play(tracks: [Self.track(1, seconds: 600), Self.track(2)], position: 100, from: "Test")
        XCTAssertEqual(player.position, 100)
        player.handleForTesting(.pause(false))
        play(100, 105)
        player.next()
        XCTAssertEqual(player.position, 200)
        XCTAssertEqual(player.index, 0, "still the mix")
        play(200, 203)
        player.previous()
        XCTAssertEqual(player.position, 200, "the start of the tune")
        player.next()
        try await settle()
        XCTAssertEqual(sink.calls.compactMap { if case .log(_, let t) = $0 { t } else { nil } }, ["t1", "t2"], "after the last tune the queue moves on")
    }

    func testATrackTakenOverFromAnotherDeviceIsNotLogged() async throws {
        let item = QueueItem(track: Self.track(1), artwork: nil)
        for position in [0.0, 80] {
            player.resume(.init(items: [item], index: 0, playing: true, position: position, shuffle: false, unshuffled: [],
                                repeatMode: .off, autoplay: false, context: nil, source: "Test"))
            // Play again while its link still loads: the same track, not a new play.
            player.setPaused(true)
            player.buffering = false
            player.setPaused(false)
            XCTAssertEqual(player.position, position)
        }
        try await settle()
        XCTAssertEqual(sink.logged, [])
    }

    func testAnotherDeviceTakingOverReportsAndMirroringSendsNothing() async throws {
        start([Self.track(1), Self.track(2)])
        play(0, 7.25)
        player.remote = { _ in }
        player.halt()
        XCTAssertNil(player.playId)
        // Mirroring: mpv events and the other device's state send nothing.
        play(0, 30)
        player.handleForTesting(.pause(true))
        let item = QueueItem(track: Self.track(2), artwork: nil)
        player.mirror(.init(items: [item], index: 0, playing: true, position: 0, shuffle: false, unshuffled: [],
                            repeatMode: .off, autoplay: false, context: nil, source: "Test"))
        player.next()
        try await settle()
        let a = sink.logged[0]
        XCTAssertEqual(sink.calls, [.log(a, track: "t1"), .update(a, 7)])
    }

    func testAFailedLogSendsNoReportsAndPlaybackCarriesOn() async throws {
        sink.logWorks = false
        start([Self.track(1), Self.track(2)])
        play(0, 8.25)
        player.handleForTesting(.pause(true))
        try await settle()
        XCTAssertEqual(sink.updates, [])
        XCTAssertEqual(player.index, 0)
        XCTAssertTrue(player.paused)
        XCTAssertEqual(player.position, 8.25)
        player.next()
        XCTAssertEqual(player.index, 1)
    }
}
