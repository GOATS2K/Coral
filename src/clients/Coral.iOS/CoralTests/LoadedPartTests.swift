import SwiftUI
import XCTest
@testable import Coral

/// Task 580: the part of the track the seek bar shows as loaded. Fake mpv events, no server; GrowingStreamTests checks
/// what a real mpv reports.
@MainActor
final class LoadedPartTests: XCTestCase {
    private var mpvBefore = 0

    override func setUp() async throws { mpvBefore = MPVLeaks.alive }
    override func tearDown() async throws { await MPVLeaks.assertBack(to: mpvBefore) }

    func testTheLoadedPartFollowsTheTrack() async throws {
        let player = Player(silentOutput: FakeSilentOutput())
        // Links never come: mpv stays out of it.
        player.fetchLink = { _, _ in nil }
        player.autoplay = false
        try await Task.sleep(for: .milliseconds(200))  // mpv's first events
        player.play(tracks: [PlayerNowPlayingTests.track(1), PlayerNowPlayingTests.track(2)], from: "Test")
        func plays(_ url: String, from start: Double = 0) throws {
            player.playing = try TrackStream(url: XCTUnwrap(URL(string: url)), start: start)
            player.setLoadedForTesting([0, 1])
        }
        func reports(_ ranges: ClosedRange<Double>..., toEnd: Bool = false) {
            player.handleForTesting(.loaded(LoadedRanges(ranges: ranges, toEnd: toEnd)))
        }

        try plays("http://server/1")
        reports(0...150)
        XCTAssertNil(player.loadedPart, "the last file's, until mpv has the new one")
        player.handleForTesting(.fileLoaded)
        reports(0...20)
        XCTAssertEqual(player.loadedPart, 0...20)
        reports(0...35)
        XCTAssertEqual(player.loadedPart, 0...35)

        // Dragged ahead: the old part stays until something is loaded there.
        player.seek(to: 100)
        reports(0...35)
        XCTAssertEqual(player.loadedPart, 0...35)
        reports(0...35, 99.5...110)
        XCTAssertEqual(player.loadedPart, 99.5...110)
        reports(0...35, 99.5...199.8, toEnd: true)
        XCTAssertEqual(player.loadedPart, 99.5...200)
        // Back into what is there: mpv has nothing new to say.
        player.seek(to: 10)
        XCTAssertEqual(player.loadedPart, 0...35)

        // A stream that begins inside the track.
        try plays("http://server/1", from: 60)
        player.seek(to: 70)
        reports(0...30)
        XCTAssertEqual(player.loadedPart, 60...90)

        // The next track, loaded whole early: mpv can say so once, before it says which track plays.
        try plays("http://server/1")
        player.appended = try TrackStream(url: XCTUnwrap(URL(string: "http://server/2")))
        player.handleForTesting(.endFile(error: nil))
        player.handleForTesting(.fileLoaded)
        reports(0...199.8, toEnd: true)
        player.handleForTesting(.playlistPos(1))
        XCTAssertEqual(player.loadedPart, 0...200)

        // A file on the phone: all of it.
        player.setLoadedForTesting([1, 0])
        player.appended = TrackStream(url: URL(filePath: "/2.flac"))
        player.handleForTesting(.playlistPos(1))
        XCTAssertEqual(player.loadedPart, 0...200)
        reports(0...12)
        XCTAssertEqual(player.loadedPart, 0...200)

        // Another device takes over.
        player.remote = { _ in }
        player.halt()
        XCTAssertNil(player.loadedPart)
        reports(0...12)
        XCTAssertNil(player.loadedPart)
    }

    /// The next track, and a jump back, show their own part at once: the end never slides back from the old one.
    func testTheFillDoesNotRunBackwards() async throws {
        let player = Player(silentOutput: FakeSilentOutput())
        player.fetchLink = { _, _ in nil }
        player.autoplay = false
        try await Task.sleep(for: .milliseconds(200))  // mpv's first events
        // One track on Repeat All follows itself: the same queue item again.
        player.play(tracks: [PlayerNowPlayingTests.track(1)], from: "Test")
        player.playing = try TrackStream(url: XCTUnwrap(URL(string: "http://server/1")))
        player.appended = player.playing
        player.setLoadedForTesting([0, 0])
        player.handleForTesting(.fileLoaded)
        func reports(_ ranges: ClosedRange<Double>...) { player.handleForTesting(.loaded(LoadedRanges(ranges: ranges))) }

        let scene = try XCTUnwrap(UIApplication.shared.connectedScenes.compactMap { $0 as? UIWindowScene }.first)
        let window = UIWindow(windowScene: scene)
        window.windowLevel = .alert + 1
        window.rootViewController = UIHostingController(rootView: LoadedFill().environment(player).environment(Accent()).background(.white).ignoresSafeArea())
        window.makeKeyAndVisible()
        defer { window.isHidden = true; window.rootViewController = nil }

        player.position = 190
        reports(150...200)
        try await Task.sleep(for: .milliseconds(700))
        XCTAssertTrue(filled(window, at: 0.9))
        player.handleForTesting(.endFile(error: nil))
        player.handleForTesting(.playlistPos(1))
        reports(0...20)
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertTrue(filled(window, at: 0.05))
        XCTAssertFalse(filled(window, at: 0.3), "the next track's fill runs back from the last one's end")

        player.position = 160
        reports(0...20, 150...180)
        try await Task.sleep(for: .milliseconds(700))
        XCTAssertTrue(filled(window, at: 0.8))
        player.position = 60
        reports(0...20, 59...70, 150...180)
        try await Task.sleep(for: .milliseconds(100))
        XCTAssertTrue(filled(window, at: 0.32))
        XCTAssertFalse(filled(window, at: 0.5), "the fill runs back after a jump back")
    }

    /// Whether the frame on screen now is drawn on (not white) at this part of its width, half way down.
    private func filled(_ window: UIWindow, at x: Double) -> Bool {
        var px = [UInt8](repeating: 0, count: 4)
        let image = UIGraphicsImageRenderer(bounds: window.bounds).image { _ in _ = window.drawHierarchy(in: window.bounds, afterScreenUpdates: false) }
        guard let cg = image.cgImage,
              let c = CGContext(data: &px, width: 1, height: 1, bitsPerComponent: 8, bytesPerRow: 4, space: CGColorSpaceCreateDeviceRGB(),
                                bitmapInfo: CGImageAlphaInfo.noneSkipLast.rawValue) else { return false }
        let w = Double(cg.width), h = Double(cg.height)
        c.draw(cg, in: CGRect(x: -(w * x).rounded(), y: -(h / 2).rounded(), width: w, height: h))
        return px[..<3].contains { $0 < 240 }
    }
}
