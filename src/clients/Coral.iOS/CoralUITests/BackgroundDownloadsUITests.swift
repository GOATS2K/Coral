import XCTest

/// An album download that goes on while Coral is off screen, with no music played. Coral reaches the test server
/// through HeldDownloads: a third of the album lands at once, and the rest waits until the test lets it go. So any
/// album works, also a small one or one the server has already converted.
final class BackgroundDownloadsUITests: CoralUITestCase {
    private var held: HeldDownloads!

    override func setUp() async throws {
        guard let server = env["CORAL_TEST_SERVER"].flatMap(URL.init(string:)), TestLibrary.sessionToken(env) != nil else {
            throw XCTSkip(TestLibrary.needsServer)
        }
        held = try HeldDownloads(to: server, free: max(1, TestLibrary.album(env).tracks.count / 3),
                                 port: env["CORAL_TEST_HELD_PORT"].flatMap(UInt16.init))
        try await super.setUp()
    }

    override func prepareLaunch() { app.launchEnvironment["CORAL_DEBUG_SERVER"] = held.url.absoluteString }

    override func tearDown() async throws {
        try await super.tearDown()
        held?.stop()
    }

    /// The Lock Screen's Live Activity ends when the last file lands, and the album is on the phone when Coral opens
    /// again. The simulator keeps Coral running a while after Home (it was 45 s and more), so a test can't wait for
    /// the suspension; testAlbumFinishesAfterCoralIsClosed covers a download with Coral not running.
    func testAlbumFinishesInTheBackground() throws {
        let albumName = try startAlbumDownload()
        lockScreen()
        waitForCard("bg-locked")
        held.releaseAll()
        waitForCardToGo("bg-ended")
        XCTAssertNotEqual(app.state, .runningForeground)
        // What Coral still had to fetch once it is open would stay held.
        held.holdAll()
        app.activate()
        XCTAssertTrue(app.buttons["Downloaded. Remove \(albumName) from this iPhone"].appears(within: 5),
                      "\(albumName) isn't on the phone after the background download")
        shot("bg-done")
    }

    /// Coral closed by the system (not swiped away) while an album downloads: iOS finishes the files and launches
    /// Coral in the background for the session's events, which records them and ends the Live Activity. The next
    /// launch lists the album.
    func testAlbumFinishesAfterCoralIsClosed() throws {
        let albumName = try startAlbumDownload()
        lockScreen()
        waitForCard("closed-locked")
        app.terminate()
        // Every file that lands from here on lands without the Coral that asked for it.
        held.releaseAll()
        // A Live Activity outlives the app; only Coral, relaunched for the session, ends it.
        waitForCardToGo("closed-ended")
        // What Coral still had to fetch once it is open would stay held.
        held.holdAll()
        app.launchArguments = []
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
        openAlbum(albumName)
        XCTAssertTrue(app.buttons["Downloaded. Remove \(albumName) from this iPhone"].appears(within: 5),
                      "\(albumName) isn't listed after the next launch")
        shot("closed-done")
    }

    /// Signs in and starts the album's download (AAC 320 with CORAL_TEST_QUALITY=aac); returns its name.
    private func startAlbumDownload() throws -> String {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        let circle = app.buttons["Download \(albumName)"].firstMatch
        XCTAssertTrue(circle.appears(within: 10), "no download circle on the album page")
        let confirm = app.buttons["download-confirm"]
        tap(circle, opens: confirm, "the download circle")
        // The sheet slides in: a tap before it stops is lost.
        settle()
        if env["CORAL_TEST_QUALITY"] == "aac" {
            tapWhenReady(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "AAC 320")).firstMatch, "AAC 320 in the quality sheet")
        }
        tapWhenReady(confirm, "Download in the quality sheet")
        let downloading = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Downloading \(albumName)")).firstMatch
        XCTAssertTrue(downloading.appears(within: 15), "the album didn't start downloading")
        return albumName
    }

    // MARK: The Lock Screen

    private let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")

    /// Home, then the Lock Screen.
    private func lockScreen() {
        XCUIDevice.shared.press(.home)
        XCTAssertTrue(springboard.wait(for: .runningForeground, timeout: 10))
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
    }

    /// Waits for the download card with its coral bar. The first time, iOS asks on the card whether Coral may show
    /// Live Activities, a few seconds after the lock, and the card's numbers stand still until Allow is tapped.
    private func waitForCard(_ name: String) {
        let allow = springboard.buttons.matching(NSPredicate(format: "label IN %@", ["Allow", "Always Allow"])).firstMatch
        let shown = waitUntil(timeout: 30) {
            if self.coralBar() { return true }
            if allow.exists, allow.isHittable { allow.tap() }
            return false
        }
        shot(name)
        if !shown { print(springboard.debugDescription) }
        XCTAssertTrue(shown, "no download card on the Lock Screen")
    }

    private func waitForCardToGo(_ name: String) {
        // Less than 2 minutes: then a card nobody updates goes grey, and its coral bar is gone too.
        let ended = waitUntil(timeout: 90) { !self.coralBar() }
        shot(name)
        XCTAssertTrue(ended, "the download card stayed on the Lock Screen")
    }

    /// Whether the screen shows the download card's coral bar (#FF6B5E).
    private func coralBar() -> Bool {
        guard let cg = XCUIScreen.main.screenshot().image.cgImage, let data = cg.dataProvider?.data,
              let p = CFDataGetBytePtr(data) else { return false }
        let bpp = cg.bitsPerPixel / 8
        var hits = 0
        for y in stride(from: cg.height / 2, to: cg.height, by: 2) {
            for x in stride(from: 0, to: cg.width, by: 2) {
                let o = y * cg.bytesPerRow + x * bpp
                // BGRA or RGBA: the bar is the only strong red with low green and blue on the Lock Screen.
                let (a, g, c) = (Int(p[o]), Int(p[o + 1]), Int(p[o + 2]))
                let (r, b) = cg.bitmapInfo.contains(.byteOrder32Little) ? (c, a) : (a, c)
                if r > 215, (80...135).contains(g), (65...125).contains(b) { hits += 1 }
            }
        }
        return hits > 150
    }
}
