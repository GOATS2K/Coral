import XCTest
@testable import Coral

/// Task 521: Pause while a track loads holds until someone presses Play, and never loads the track again. A real mpv
/// plays short silent files with no audio device; the test decides when each link comes.
@MainActor
final class PauseWhileLoadingTests: XCTestCase {
    /// The server's links: held until `answer`.
    @MainActor
    private final class Links {
        private(set) var asked = 0
        private var held: [CheckedContinuation<URL?, any Error>] = []

        func link() async throws -> URL? {
            asked += 1
            return try await withCheckedThrowingContinuation { held.append($0) }
        }
        func answer(_ result: Result<URL?, any Error>) {
            for h in held { h.resume(with: result) }
            held = []
        }
    }

    private var mpvBefore = 0
    private var audioOutput: String?
    private var file: URL!
    private var links: Links!
    private var player: Player!

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        audioOutput = ProcessInfo.processInfo.environment["MPV_AO"]
        setenv("MPV_AO", "null", 1)
        file = FileManager.default.temporaryDirectory.appending(path: "PauseWhileLoading-\(UUID().uuidString).wav")
        try Self.silence(seconds: 60).write(to: file)
        links = Links()
        player = Player(silentOutput: FakeSilentOutput())
        player.fetchLink = { [links] _, _ in try await links!.link().map { TrackStream(url: $0) } }
        player.retryDelay = .milliseconds(50)
        player.autoplay = false
        try await Task.sleep(for: .milliseconds(200))  // mpv's first events
    }

    override func tearDown() async throws {
        links.answer(.success(nil))
        player = nil
        if let audioOutput { setenv("MPV_AO", audioOutput, 1) } else { unsetenv("MPV_AO") }
        try? FileManager.default.removeItem(at: file)
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    // MARK: Helpers

    /// A mono 8 kHz WAV file.
    private static func silence(seconds: Int) -> Data {
        let rate = 8000, bytes = seconds * rate * 2
        var wav = Data()
        func add(_ v: Int, bytes n: Int) { for i in 0..<n { wav.append(UInt8(truncatingIfNeeded: v >> (8 * i))) } }
        wav += Data("RIFF".utf8); add(36 + bytes, bytes: 4); wav += Data("WAVEfmt ".utf8); add(16, bytes: 4)
        add(1, bytes: 2); add(1, bytes: 2)                  // PCM, mono
        add(rate, bytes: 4); add(rate * 2, bytes: 4)
        add(2, bytes: 2); add(16, bytes: 2)                 // 16 bits
        wav += Data("data".utf8); add(bytes, bytes: 4)
        return wav + Data(count: bytes)
    }

    private func eventually(_ what: String, line: UInt = #line, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(15)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(condition(), what, line: line)
    }

    /// Taps a track (one track, so nothing is appended after it) and waits until its link is asked for.
    private func tapTrack(_ n: Int = 1) async {
        let before = links.asked
        player.play(tracks: [PlayerNowPlayingTests.track(n)], from: "Test")
        await eventually("no link asked for") { links.asked == before + 1 }
    }

    private func linkComes() { links.answer(.success(file)) }

    private func assertPlays(line: UInt = #line) async {
        await eventually("no sound", line: line) { !player.waiting && player.position > 0 }
        XCTAssertFalse(player.paused, line: line)
        XCTAssertEqual(player.publishedNowPlaying?.rate, 1, line: line)
    }

    /// The track is in mpv, and half a second later there is still no sound. Other devices see it paused.
    private func assertLoadedAndSilent(line: UInt = #line) async throws {
        await eventually("the track didn't load", line: line) { !player.idle && !player.buffering }
        try await Task.sleep(for: .milliseconds(500))
        assertPaused(line: line)
    }

    private func assertPaused(line: UInt = #line) {
        XCTAssertTrue(player.paused, line: line)
        XCTAssertEqual(player.position, 0, line: line)
        XCTAssertEqual(player.publishedNowPlaying?.playing, false, line: line)
        XCTAssertFalse(player.nowPlaying?.rate == 1, line: line)
    }

    // MARK: Tests

    func testATrackPlaysWhenItsLinkComes() async {
        await tapTrack()
        linkComes()
        await assertPlays()
    }

    func testPauseBeforeTheLinkComes() async throws {
        await tapTrack()
        player.toggle()
        assertPaused()
        linkComes()
        try await assertLoadedAndSilent()
        XCTAssertEqual(links.asked, 1, "Pause loaded the track again")
        player.toggle()
        await assertPlays()
        XCTAssertEqual(links.asked, 1, "Play starts the loaded track")
    }

    func testPauseBetweenTheLinkAndTheFirstSound() async throws {
        await tapTrack()
        linkComes()
        await eventually("mpv didn't get the track") { !player.loaded.isEmpty }
        XCTAssertTrue(player.waiting)
        player.toggle()
        assertPaused()
        try await assertLoadedAndSilent()
        XCTAssertEqual(links.asked, 1)
        player.toggle()
        await assertPlays()
        XCTAssertEqual(links.asked, 1)
    }

    func testPauseThenPlayBeforeTheLinkComes() async {
        await tapTrack()
        player.toggle()
        player.toggle()
        XCTAssertFalse(player.paused)
        XCTAssertTrue(player.buffering)
        linkComes()
        await assertPlays()
        XCTAssertEqual(links.asked, 1, "the track was loading already")
    }

    func testPauseWhileTheServerIsGoneAndItComesBack() async throws {
        await tapTrack()
        links.answer(.failure(APIError.unreachable))
        await eventually("no error") { player.error != nil }
        player.toggle()
        assertPaused()
        await eventually("no retry") { links.asked == 2 }
        assertPaused()
        links.answer(.failure(APIError.unreachable))
        await eventually("no second retry") { links.asked == 3 }
        linkComes()
        try await assertLoadedAndSilent()
        XCTAssertNil(player.error)
        player.toggle()
        await assertPlays()
        XCTAssertEqual(links.asked, 3)
    }

    // MARK: A seek while the track loads

    /// It plays from `start`: the first positions after the load are there.
    private func assertPlays(from start: Double, line: UInt = #line) async {
        await assertPlays(line: line)
        XCTAssertEqual(player.position, start, accuracy: 2, line: line)
        XCTAssertNil(player.startsAt, line: line)
    }

    func testAStartInsideTheTrack() async {
        player.play(tracks: [PlayerNowPlayingTests.track(1)], position: 30, from: "Test")
        await eventually("no link asked for") { links.asked == 1 }
        linkComes()
        await assertPlays(from: 30)
    }

    func testASeekBeforeTheLinkComes() async {
        await tapTrack()
        player.seek(to: 20)
        player.seek(to: 40)
        XCTAssertEqual(player.position, 40)
        linkComes()
        await assertPlays(from: 40)
        XCTAssertEqual(links.asked, 1)
    }

    func testASeekBetweenTheLinkAndTheFile() async {
        await tapTrack()
        linkComes()
        // Seeks in the moment mpv got the link: its answer that the file is there comes later.
        let end = Date().addingTimeInterval(15)
        while player.loaded.isEmpty, Date() < end { await Task.yield() }
        XCTAssertNotNil(player.startsAt, "the file isn't there yet")
        player.seek(to: 40)
        await assertPlays(from: 40)
    }

    func testASeekWhileTheServerIsGone() async {
        // By the retry, and by Play.
        for pressPlay in [false, true] {
            if pressPlay { player.retryDelay = .milliseconds(800) }
            await tapTrack()
            let asked = links.asked
            links.answer(.failure(APIError.unreachable))
            await eventually("no error") { player.error != nil }
            player.seek(to: 40)
            if pressPlay { player.setPaused(false) }
            await eventually("not tried again") { links.asked == asked + 1 }
            XCTAssertEqual(player.position, 40)
            linkComes()
            await assertPlays(from: 40)
        }
    }

    /// Play on: a tune tapped on another device comes as PlayTracks, and Seek right after it.
    func testAnotherDevicesSeekRightAfterItsTrack() async {
        let remote = RemoteControl(player: player)
        var play = HubCommand(kind: .PlayTracks, trackIds: ["t1"], startIndex: 0)
        play.tracks = [PlayerNowPlayingTests.track(1)]
        remote.execute(play)
        remote.execute(HubCommand(kind: .Seek, positionMs: 40_000))
        await eventually("no link asked for") { links.asked == 1 }
        linkComes()
        await assertPlays(from: 40)
    }

    /// The mix ended, and a tap on a tune starts it there.
    func testASeekAfterTheEnd() async {
        await tapTrack()
        linkComes()
        await assertPlays()
        player.seek(to: 59.5)
        await eventually("not at the end") { player.idle && player.paused }
        player.seek(to: 20)
        player.setPaused(false)
        await eventually("no link asked for") { links.asked == 2 }
        linkComes()
        await assertPlays(from: 20)
    }

    /// The headphones' and Control Center's toggle is the same command as the lock screen's.
    func testTheLockScreensPause() async throws {
        for command in [LockScreenCommand.pause, .toggle] {
            await tapTrack()
            let asked = links.asked
            player.lockScreen(command)
            assertPaused()
            linkComes()
            try await assertLoadedAndSilent()
            player.lockScreen(.play)
            await assertPlays()
            XCTAssertEqual(links.asked, asked)
        }
    }

    func testAnotherDevicesPause() async throws {
        let remote = RemoteControl(player: player)
        await tapTrack()
        remote.execute(HubCommand(kind: .Pause))
        assertPaused()
        XCTAssertFalse(remote.stateReport(playing: !player.paused && !player.waiting).isPlaying)
        linkComes()
        try await assertLoadedAndSilent()
        XCTAssertFalse(remote.stateReport(playing: !player.paused && !player.waiting).isPlaying)
        remote.execute(HubCommand(kind: .Play))
        await assertPlays()
        XCTAssertTrue(remote.stateReport(playing: !player.paused && !player.waiting).isPlaying)
        XCTAssertEqual(links.asked, 1)
    }

    /// The track before still sounds while the new one's link loads: Pause stops it, and Play doesn't bring it back.
    func testPauseWhileTheTrackBeforeStillPlays() async throws {
        await tapTrack(1)
        linkComes()
        await assertPlays()
        await tapTrack(2)
        player.toggle()
        try await Task.sleep(for: .milliseconds(300))
        assertPaused()
        linkComes()
        try await assertLoadedAndSilent()
        await tapTrack(3)
        XCTAssertFalse(player.paused, "a new track plays")
        linkComes()
        await assertPlays()
    }

    /// A track that can't play is skipped after 2.5 s: the next one keeps to the Pause.
    func testPauseBeforeATrackThatCannotPlay() async throws {
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        await eventually("no link asked for") { links.asked == 1 }
        player.toggle()
        links.answer(.success(file.appendingPathExtension("missing")))
        await eventually("no error") { player.canSkipError }
        // The second link asked for is the gapless one of the track after; the third is the skip's.
        await eventually("not skipped") { player.index == 1 && links.asked == 3 }
        assertPaused()
        linkComes()
        try await assertLoadedAndSilent()
    }

    /// Task 561: the queue moves the loading track. mpv gets the track that follows its new place.
    func testAReorderWhileTheLinkLoads() async {
        let items = (1...3).map { QueueItem(track: LocalFallbackTests.track($0), artwork: nil) }
        player.play(items, at: 2, from: "Test")
        await eventually("the link was asked for") { links.asked == 1 }
        player.editQueue { $0 = [items[2], items[0], items[1]] }
        links.answer(.success(file))
        await eventually("the next link was asked for") { links.asked == 2 }
        links.answer(.success(file))
        await eventually("the next track is ready") { player.loaded == [0, 1] }
        XCTAssertEqual(player.current?.id, items[2].id)
    }
}
