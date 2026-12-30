import Network
import XCTest
@testable import Coral

/// Task 578: a converted track is a playlist that grows while the server makes it. A real mpv plays silent ones from a
/// small server in the test, with no audio device.
@MainActor
final class GrowingStreamTests: XCTestCase {
    private var mpvBefore = 0
    private var audioOutput: String?
    private var server: PlaylistServer!
    private var player: Player!
    private var sink: PlayReportTests.FakeSink!
    /// The links asked for: the track and where it is to play.
    private var asked: [String] = []
    /// Links of this track wait until it is nil.
    private var held: String?

    override func setUp() async throws {
        mpvBefore = MPVLeaks.alive
        audioOutput = ProcessInfo.processInfo.environment["MPV_AO"]
        setenv("MPV_AO", "null", 1)
        server = try PlaylistServer()
        await eventually("no test server") { self.server.port != nil }
        sink = PlayReportTests.FakeSink()
        player = Player(silentOutput: FakeSilentOutput())
        player.playSink = { [sink] in sink }
        player.fetchLink = { [weak self] in try await self?.link($0, $1) }
        player.autoplay = false
    }

    override func tearDown() async throws {
        held = nil
        player = nil
        server.stop()
        if let audioOutput { setenv("MPV_AO", audioOutput, 1) } else { unsetenv("MPV_AO") }
        await MPVLeaks.assertBack(to: mpvBefore)
    }

    /// As the server answers: the stream begins at the whole second. A link from 60 s comes only after the next seek.
    private func link(_ track: Track, _ position: Double) async throws -> TrackStream? {
        asked.append("\(track.id) \(position)")
        while position == 60, player?.position == 60 { try await Task.sleep(for: .milliseconds(10)) }
        while held == track.id { try await Task.sleep(for: .milliseconds(10)) }
        let start = min(Int(position), 198)
        return try TrackStream(url: XCTUnwrap(URL(string: "http://127.0.0.1:\(XCTUnwrap(server.port))/\(start)/playlist.m3u8")),
                               start: Double(start), grows: true)
    }

    private func eventually(_ what: String, line: UInt = #line, _ condition: () -> Bool) async {
        let end = Date().addingTimeInterval(15)
        while !condition(), Date() < end { try? await Task.sleep(for: .milliseconds(10)) }
        XCTAssertTrue(condition(), what, line: line)
    }

    func testTheLengthStaysWhileTheTrackIsConverted() async {
        server.made = 4
        player.play(tracks: [PlayerNowPlayingTests.track(1)], from: "Test")
        await eventually("no sound") { player.position > 0 && player.made > 0 }
        XCTAssertLessThan(player.made, 20, "mpv has only the first part")
        XCTAssertEqual(player.duration, 200)
        server.made = 12
        await eventually("mpv didn't see more of the track") { player.made > 20 }
        XCTAssertEqual(player.duration, 200)
        XCTAssertEqual(player.publishedNowPlaying?.duration, 200)
    }

    /// Dragged ahead of what is converted, twice, then to the end before the next track's link came.
    func testASeekPastTheConvertedPart() async {
        server.made = 4
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        await eventually("no sound") { player.position > 0 && player.made > 0 }
        player.seek(to: 60)
        await eventually("no link asked for") { asked.contains("t1 60.0") }
        player.seek(to: 100)  // while that link loads
        await eventually("doesn't play from there") { !player.waiting && player.position > 100 }
        XCTAssertEqual(player.position, 101, accuracy: 1)
        await eventually("no loaded part") { player.loadedPart != nil }
        XCTAssertEqual(player.loadedPart?.lowerBound ?? 0, 100, accuracy: 1, "the seek bar's fill begins there")
        XCTAssertEqual(player.duration, 200)
        XCTAssertTrue(asked.contains("t1 100.0"), "\(asked)")
        XCTAssertEqual(player.index, 0)
        XCTAssertEqual(sink.logged.count, 1, "a seek is the same play")

        held = "t2"
        player.seek(to: 199.5)
        await eventually("the track didn't end") { player.idle }
        held = nil
        await eventually("the next track didn't start") { player.index == 1 && !player.waiting && player.position > 0 }
        XCTAssertLessThan(player.position, 5)
        XCTAssertFalse(player.paused)
    }

    /// mpv opens the next track before this one ends, when much of it is made but not all.
    func testTheNextTrackStartsAtItsBeginning() async {
        server.made = 40
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], position: 194, from: "Test")
        await eventually("the next track didn't start") { player.index == 1 && !player.waiting && player.position > 0 }
        XCTAssertLessThan(player.position, 5)
        XCTAssertEqual(asked, ["t1 194.0", "t2 0.0"], "it follows on its own")
    }

    /// Dragged to the very end while paused: it stays paused, and Play goes on to the next track.
    func testASeekToTheEndWhilePaused() async {
        server.made = 4
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        await eventually("no sound") { player.position > 0 && player.made > 0 }
        player.setPaused(true)
        await eventually("not paused") { player.paused }
        held = "t2"
        player.seek(to: 200.5)  // where the test's stream has no audio
        await eventually("not loaded") { !player.buffering }
        XCTAssertTrue(player.paused)
        XCTAssertNil(player.error)
        player.setPaused(false)
        await eventually("the track didn't end") { player.index == 1 }
        XCTAssertNil(player.error)
        held = nil
        await eventually("the next track didn't start") { !player.waiting && player.position > 0 }
        XCTAssertFalse(player.paused)
    }
}

/// Serves /<start>/playlist.m3u8 of a 200 s track: silence in parts of about 2 s, `made` of them so far.
@MainActor
private final class PlaylistServer {
    var made = 0
    private(set) var port: UInt16?
    private let listener: NWListener
    /// Silence from ffmpeg, as the server makes it (fMP4, AAC): 8 kHz, 2.048 s a part.
    private static let header = decoded("""
        AAAAHGZ0eXBpc281AAACAGlzbzVpc282bXA0MQAAAuFtb292AAAAbG12aGQAAAAAAAAAAAAAAAAAAB9AAAAAAAABAAABAAAAAAAAAAAAAAAAAQ
        AAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAACAAAB43RyYWsAAABcdGtoZAAAAAMA
        AAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAAAAAAAAQEAAAAAAQAAAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAEAAAAAAAAAAAAAAAAAAAC
        RlZHRzAAAAHGVsc3QAAAAAAAAAAQAAAAAAAAAAAAEAAAAAAVttZGlhAAAAIG1kaGQAAAAAAAAAAAAAAAAAAB9AAAAAAFXEAAAAAAAtaGRscgAA
        AAAAAAAAc291bgAAAAAAAAAAAAAAAFNvdW5kSGFuZGxlcgAAAAEGbWluZgAAABBzbWhkAAAAAAAAAAAAAAAkZGluZgAAABxkcmVmAAAAAAAAAA
        EAAAAMdXJsIAAAAAEAAADKc3RibAAAAH5zdHNkAAAAAAAAAAEAAABubXA0YQAAAAAAAAABAAAAAAAAAAAAAQAQAAAAAB9AAAAAAAA2ZXNkcwAA
        AAADgICAJQABAASAgIAXQBUAAAAAAB9AAAAfQAWAgIAFFYhW5QAGgICAAQIAAAAUYnRydAAAAAAAAB9AAAAfQAAAABBzdHRzAAAAAAAAAAAAAA
        AQc3RzYwAAAAAAAAAAAAAAFHN0c3oAAAAAAAAAAAAAAAAAAAAQc3RjbwAAAAAAAAAAAAAAKG12ZXgAAAAgdHJleAAAAAAAAAABAAAAAQAAAAAA
        AAAAAAAAAAAAAGJ1ZHRhAAAAWm1ldGEAAAAAAAAAIWhkbHIAAAAAAAAAAG1kaXJhcHBsAAAAAAAAAAAAAAAALWlsc3QAAAAlqXRvbwAAAB1kYX
        RhAAAAAQAAAABMYXZmNjMuMTYuMTAw
        """)
    private static let part = decoded("""
        AAAAGHN0eXBtc2RoAAAAAG1zZGhtc2l4AAAANHNpZHgBAAAAAAAAAQAAH0AAAAAAAABAAAAAAAAAAAAAAAAAAQAAAKwAAEAAgAAAAAAAAGRtb2
        9mAAAAEG1maGQAAAAAAAAAAgAAAEx0cmFmAAAAHHRmaGQAAgA4AAAAAQAABAAAAAAEAgAAAAAAABR0ZmR0AQAAAAAAAAAAAEAAAAAAFHRydW4A
        AAABAAAAEAAAAGwAAABIbWRhdAAAIAcAACAHAAAgBwAAIAcAACAHAAAgBwAAIAcAACAHAAAgBwAAIAcAACAHAAAgBwAAIAcAACAHAAAgBwAAIA
        c=
        """)

    private static func decoded(_ base64: String) -> Data { Data(base64Encoded: base64, options: .ignoreUnknownCharacters) ?? Data() }

    /// Part n: the same silence, with its time in the stream (`tfdt`, in samples). A `free` box makes it 4 KB more, since
    /// mpv waits for a few KB before it plays.
    private static func part(_ n: Int) -> Data {
        var data = part
        guard let tfdt = data.range(of: Data("tfdt".utf8)) else { return data }
        let time = UInt64(n * 16_384)
        data.replaceSubrange(tfdt.upperBound + 4..<tfdt.upperBound + 12, with: (0..<8).map { UInt8(truncatingIfNeeded: time >> (56 - 8 * $0)) })
        return data + Data([0, 0, 16, 0]) + Data("free".utf8) + Data(count: 4088)
    }

    init() throws {
        listener = try NWListener(using: .tcp)
        listener.stateUpdateHandler = { [weak self] state in
            // The listener and its connections call back on the main queue, so on the main actor.
            MainActor.assumeIsolated { if state == .ready { self?.port = self?.listener.port?.rawValue } }
        }
        // On the main queue, as above.
        listener.newConnectionHandler = { [weak self] c in MainActor.assumeIsolated { c.start(queue: .main); self?.answer(c) } }
        listener.start(queue: .main)
    }

    func stop() { listener.cancel() }

    private func answer(_ connection: NWConnection) {
        connection.receive(minimumIncompleteLength: 1, maximumLength: 16_384) { [weak self] data, _, _, _ in
            // On the main queue, as above.
            MainActor.assumeIsolated {
                guard let self, let request = data.map({ String(decoding: $0, as: UTF8.self) }) else { return connection.cancel() }
                let path = request.split(separator: " ").dropFirst().first ?? ""
                let start = Int(path.split(separator: "/").first ?? "") ?? 0
                let body = if path.hasSuffix(".m3u8") { Data(self.playlist(from: start).utf8) } else if path.hasSuffix(".mp4") { Self.header } else {
                    Self.part(Int(path.split(separator: "/").last?.dropLast(4) ?? "") ?? 0)
                }
                let head = "HTTP/1.1 200 OK\r\nContent-Length: \(body.count)\r\nConnection: close\r\n\r\n"
                connection.send(content: Data(head.utf8) + body, completion: .contentProcessed { _ in connection.cancel() })
            }
        }
    }

    private func playlist(from start: Int) -> String {
        let left = (200 - start) / 2
        let parts = (0..<min(made, left)).map { "#EXTINF:2.048,\n\($0).m4s\n" }.joined()
        return "#EXTM3U\n#EXT-X-VERSION:7\n#EXT-X-TARGETDURATION:2\n#EXT-X-PLAYLIST-TYPE:EVENT\n#EXT-X-MEDIA-SEQUENCE:0\n#EXT-X-MAP:URI=\"init.mp4\"\n"
            + parts + (made >= left ? "#EXT-X-ENDLIST\n" : "")
    }
}
