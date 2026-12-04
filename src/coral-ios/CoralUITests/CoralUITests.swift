import XCTest

/// Drives the real app against a running Coral server. Configure with environment variables:
/// CORAL_TEST_SERVER, CORAL_TEST_USER, CORAL_TEST_PASSWORD, CORAL_TEST_SHOTS (folder for screenshots).
final class CoralUITests: XCTestCase {
    let env = ProcessInfo.processInfo.environment
    var app: XCUIApplication!
    var shots: URL?

    override func setUp() {
        continueAfterFailure = false
        shots = env["CORAL_TEST_SHOTS"].map { URL(fileURLWithPath: $0) }
        app = XCUIApplication()
        // CORAL_TEST_NO_RESET keeps the signed-in session from the previous run (design review shots).
        app.launchArguments = env["CORAL_TEST_NO_RESET"] == nil ? ["-uitest-reset"] : []
        if let ao = env["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
        app.launch()
    }

    func shot(_ name: String) {
        guard let shots else { return }
        try? XCUIScreen.main.screenshot().pngRepresentation.write(to: shots.appending(path: "\(name).png"))
    }

    func signIn() {
        let server = app.textFields["server"]
        XCTAssertTrue(server.waitForExistence(timeout: 10))
        server.tap(); server.typeText(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032")
        app.textFields["username"].tap(); app.textFields["username"].typeText(env["CORAL_TEST_USER"] ?? "tester")
        typePassword(env["CORAL_TEST_PASSWORD"] ?? "")
        app.buttons["Sign in"].tap()
        let hub = app.buttons["Account"].waitForExistence(timeout: 20)
        if !hub { shot("signin-failed") }
        XCTAssertTrue(hub, "hub did not appear")
        let notNow = app.buttons["Not Now"]
        if notNow.waitForExistence(timeout: 3) { notNow.tap() }
        XCTAssertTrue(app.staticTexts["Recently added"].waitForExistence(timeout: 20), "library did not load")
        sleep(2)
    }

    /// The first secure-field entry after a simulator boot sometimes drops keystrokes; retry until it sticks.
    func typePassword(_ pw: String) {
        let f = app.secureTextFields["password"]
        for _ in 0..<3 {
            f.tap()
            // A retry starts from an empty field, so a dropped check doesn't leave the password typed twice.
            if let v = f.value as? String, !v.isEmpty, v != f.placeholderValue {
                f.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: v.count + 4))
            }
            f.typeText(pw)
            if let v = f.value as? String, v.count == pw.count { return }
            sleep(1)
        }
    }

    func testWrongPasswordShowsError() {
        let server = app.textFields["server"]
        XCTAssertTrue(server.waitForExistence(timeout: 10))
        server.tap(); server.typeText(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032")
        app.textFields["username"].tap(); app.textFields["username"].typeText("tester")
        typePassword("nope")
        app.buttons["Sign in"].tap()
        XCTAssertTrue(app.staticTexts["Username or password is incorrect"].waitForExistence(timeout: 10))
        shot("00-signin-error")
    }

    func testBrowsePlayAndControl() throws {
        signIn()
        shot("01-home")

        // Swipe through the hub sections.
        let pages = app.scrollViews.firstMatch
        pages.swipeLeft(); sleep(1); shot("02-artists")
        pages.swipeLeft(); sleep(2); shot("03-albums")
        pages.swipeLeft(); sleep(1); shot("04-playlists")
        app.buttons["Home"].firstMatch.tap(); sleep(1)

        // Pull down to search.
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        start.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)))
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5), "pull to search did not open search")
        field.typeText("Midnight Marauders")
        let album = app.buttons["Midnight Marauders by A Tribe Called Quest"]
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(1); shot("05-search")
        album.tap()

        // Album sleeve.
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(2); shot("06-album")
        app.swipeUp(); sleep(1); shot("07-album-scrolled")
        app.swipeDown(); sleep(1)

        // Play: the now playing sheet opens and time advances.
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        let seek = app.otherElements["Seek"]
        XCTAssertTrue(seek.waitForExistence(timeout: 10))
        sleep(6)
        let v1 = seek.value as? String ?? ""
        shot("08-now-playing")
        sleep(3)
        let v2 = seek.value as? String ?? ""
        XCTAssertNotEqual(v1, v2, "playback position did not advance (\(v1))")
        XCTAssertFalse(v1.hasPrefix("0:00 of"), "nothing played: \(v1)")

        // Next track changes the title.
        app.buttons["np-next"].tap(); sleep(4)
        shot("09-next-track")

        // More options opens the track menu; tapping outside closes it.
        app.buttons["More options"].tap(); sleep(1)
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Go to album")).firstMatch.waitForExistence(timeout: 3), "More options menu did not open")
        shot("09b-more-options")
        app.buttons["Close options"].firstMatch.tap(); sleep(1)

        // Scroll the sheet: compact header and the up next list, then all the way to the end.
        app.swipeUp(); sleep(1); shot("10-now-playing-scrolled")
        for _ in 0..<6 { app.swipeUp(velocity: .fast) }
        sleep(2); shot("10b-now-playing-end")
        // Pull past the end: the glass must stay stuck to the bottom.
        let low = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8))
        low.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)), withVelocity: .slow, thenHoldForDuration: 0.6)
        shot("10c-now-playing-overscroll-end")
        // Back to the top from the compact header (swiping down past the top would close the player).
        app.buttons["Back to the top"].tap()
        sleep(2)

        // Pause.
        let play = app.buttons["np-play"]
        XCTAssertEqual(play.label, "Pause")
        play.tap(); sleep(1)
        XCTAssertEqual(play.label, "Play", "pause did not pause")
        shot("11-paused")
        play.tap(); sleep(1)

        // Pull down on the art: the player closes.
        let art = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.22))
        art.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)))
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 5), "pulling down on the art did not close the player")
        sleep(1); shot("12-mini-player")
        XCTAssertFalse(app.buttons["Close player"].exists, "now playing is still on screen after closing")

        // The close button works too.
        app.buttons["Open now playing"].tap(); sleep(2)
        app.buttons["Close player"].tap(); sleep(2)
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.buttons["Close player"].exists, "now playing is still on screen after closing")
        shot("12b-after-close")

        // Artist page from the album.
        app.buttons["A Tribe Called Quest"].firstMatch.tap(); sleep(3)
        shot("13-artist")
        app.buttons["Back"].firstMatch.tap(); sleep(1)
        app.buttons["Back"].firstMatch.tap(); sleep(2)
        shot("14-home-after-play")

        // Account sheet.
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        shot("15-account")
        app.buttons["Dark"].tap(); sleep(1)
        shot("16-account-dark")
        app.swipeDown(velocity: .fast); sleep(1)
        shot("17-home-dark")

        // Lock the device: the lock screen should show Coral's now playing controls.
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        sleep(3)
        XCUIDevice.shared.press(.home)
        sleep(2)
        shot("18-lock-screen")
        unlock()
    }
}

extension CoralUITests {
    /// Lock screen / Control Center: Coral's Now Playing controls drive the player.
    func testLockScreenControls() throws {
        // Sign-in through the UI is covered by the other tests; start signed in.
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_SERVER"] ?? "http://localhost:5032"
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = env["CORAL_TEST_TOKEN"] ?? ""
        app.launch()
        XCTAssertTrue(app.buttons["Search"].firstMatch.waitForExistence(timeout: 15))
        app.buttons["Search"].firstMatch.tap()
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.typeText("Midnight Marauders")
        let album = app.buttons["Midnight Marauders by A Tribe Called Quest"]
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        sleep(4)

        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        sleep(2)
        XCUIDevice.shared.press(.home) // wakes to the lock screen
        sleep(2)
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        shot("19-lock")
        print("LOCK SCREEN TREE: \(springboard.debugDescription)")
        let labels = "see tree above"
        XCTAssertTrue(springboard.staticTexts.containing(NSPredicate(format: "label CONTAINS 'Tour Guide'")).firstMatch.waitForExistence(timeout: 10)
                      || springboard.otherElements.containing(NSPredicate(format: "label CONTAINS 'Tour Guide'")).firstMatch.exists, "lock screen shows no now playing")
        shot("20-lock-before")

        let pause = springboard.buttons["Pause"]
        XCTAssertTrue(pause.waitForExistence(timeout: 5), "no Pause button on lock screen: \(labels)")
        pause.tap(); sleep(2)
        XCTAssertTrue(springboard.buttons["Play"].waitForExistence(timeout: 5), "lock screen pause did not pause")
        shot("21-lock-paused")
        springboard.buttons["Play"].tap(); sleep(2)

        let next = springboard.buttons["Next Track"].exists ? springboard.buttons["Next Track"] : springboard.buttons["Next"]
        XCTAssertTrue(next.exists, "no next button: \(labels)")
        next.tap()
        XCTAssertTrue(springboard.staticTexts["Steve Biko (Stir It Up)"].waitForExistence(timeout: 10), "lock screen next did not advance")
        shot("22-lock-next")
        unlock()
    }

    /// Back from the lock screen so later tests start on an unlocked device.
    func unlock() {
        XCUIDevice.shared.press(.home)
        let sb = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        sb.swipeUp(velocity: .fast)
        sleep(1)
    }
}

extension CoralUITests {
    /// Design review shots: Now playing for one album in one appearance (CORAL_TEST_ALBUM, CORAL_TEST_SCHEME, CORAL_TEST_TAG).
    func testGuardianNowPlaying() throws {
        let albumName = env["CORAL_TEST_ALBUM"] ?? "Midnight Marauders"
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "g"
        if env["CORAL_TEST_NO_RESET"] == nil { signIn() } else { XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); sleep(3) }
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        app.buttons[scheme].tap(); sleep(1)
        app.swipeDown(velocity: .fast); sleep(1)
        shot("\(tag)-home")
        app.buttons["Search"].firstMatch.tap()
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + " by")).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        sleep(5); shot("\(tag)-np")
        if env["CORAL_TEST_PLAYON"] != nil {
            app.buttons["Play on"].firstMatch.tap(); sleep(1); shot("\(tag)-playon")
            app.buttons["Close Play on"].firstMatch.tap(); sleep(1)
        }
        (app.buttons.matching(identifier: "More options").allElementsBoundByIndex.last { $0.isHittable } ?? app.buttons["More options"].firstMatch).tap(); sleep(1); shot("\(tag)-menu")
        app.buttons["Close options"].firstMatch.tap(); sleep(1)
        app.swipeUp(); sleep(1); shot("\(tag)-scrolled")
        for _ in 0..<6 { app.swipeUp(velocity: .fast) }
        sleep(2); shot("\(tag)-end")
        app.buttons["Back to the top"].tap(); sleep(2)
        app.buttons["np-play"].tap(); sleep(1); shot("\(tag)-paused")
        app.buttons["np-play"].tap(); sleep(1)
        app.buttons["Close player"].tap(); sleep(2); shot("\(tag)-mini")
    }

    /// Design review: Home scrolled (inline bar, R15HomeSections) with the mini player, in the current session.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in. CORAL_TEST_ALBUM picks what plays.
    func testGuardianHomeScrolled() throws {
        let albumName = env["CORAL_TEST_ALBUM"] ?? "Midnight Marauders"
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "h"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        app.buttons[scheme].tap(); sleep(1)
        app.swipeDown(velocity: .fast); sleep(1)
        app.buttons["Search"].firstMatch.tap()
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + " by")).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        sleep(4); shot("\(tag)-np")
        app.buttons["More options"].tap(); sleep(1); shot("\(tag)-menu")
        app.buttons["Close options"].firstMatch.tap(); sleep(1)
        app.buttons["Close player"].tap(); sleep(2)
        app.tabBars.buttons["Home"].firstMatch.tap(); sleep(2)
        shot("\(tag)-home")
        let w = app.windows.firstMatch
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35)))
        sleep(2); shot("\(tag)-home-scrolled")
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3)))
        sleep(2); shot("\(tag)-home-scrolled2")
    }
    /// Design review (R16): pull to search held mid-pull and armed, for host-side screenshots (simctl) during the holds.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in.
    func testGuardianPull() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        app.buttons[scheme].tap(); sleep(1)
        app.swipeDown(velocity: .fast); sleep(2)
        let w = app.windows.firstMatch
        let top = w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)), withVelocity: 300, thenHoldForDuration: 5)
        sleep(3)
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)), withVelocity: 300, thenHoldForDuration: 5)
        sleep(3)
        shot("pull-after-\(scheme)")
    }

    /// Design review (R16CantPlay): play a track whose file is missing (CORAL_TEST_TRACK on CORAL_TEST_ALBUM).
    func testGuardianCantPlay() throws {
        let albumName = env["CORAL_TEST_ALBUM"] ?? "Midnight Marauders"
        let trackName = env["CORAL_TEST_TRACK"] ?? "Steve Biko"
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "cp"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        app.buttons[scheme].tap(); sleep(1)
        app.swipeDown(velocity: .fast); sleep(1)
        app.buttons["Search"].firstMatch.tap()
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + " by")).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        let row = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", trackName)).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 5))
        row.tap()
        sleep(6); shot("\(tag)-np")
        if app.buttons["Skip"].exists { shot("\(tag)-skip-found") }
    }
}

extension CoralUITests {
    /// Design review (R17): album, artist and discography pages. Run with CORAL_TEST_NO_RESET=1 after a run that
    /// signed in. CORAL_TEST_ALBUM picks the album, CORAL_TEST_SCHEME the appearance, CORAL_TEST_TAG the shot prefix.
    func testGuardianLibraryPages() throws {
        let albumName = env["CORAL_TEST_ALBUM"] ?? "A Little While Longer"
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "lib"
        if app.textFields["server"].waitForExistence(timeout: 3) {
            app.textFields["server"].tap(); app.textFields["server"].typeText(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032")
            app.textFields["username"].tap(); app.textFields["username"].typeText(env["CORAL_TEST_USER"] ?? "tester")
            app.secureTextFields["password"].tap(); sleep(1); app.secureTextFields["password"].typeText(env["CORAL_TEST_PASSWORD"] ?? "")
            app.buttons["Sign in"].tap()
            if app.buttons["Not Now"].waitForExistence(timeout: 8) { app.buttons["Not Now"].tap() }
            sleep(4)
        }
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        app.buttons[scheme].tap(); sleep(1)
        app.swipeDown(velocity: .fast); sleep(1)
        app.buttons["Search"].firstMatch.tap()
        let field = app.textFields["Search your library"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + " by")).firstMatch
        sleep(3); shot("\(tag)-search")
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(4); shot("\(tag)-album")
        app.buttons["More options"].firstMatch.tap(); sleep(1); shot("\(tag)-album-menu")
        app.tap(); sleep(1)
        // CORAL_TEST_PLAY: play the album once so the artist page has "Your most played" and the album shows its playing track.
        if env["CORAL_TEST_PLAY"] != nil {
            app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
            if app.buttons["Close player"].waitForExistence(timeout: 10) { sleep(3); app.buttons["Close player"].tap() }
            sleep(3); shot("\(tag)-album-playing")
        }
        let w = app.windows.firstMatch
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.25)))
        sleep(2); shot("\(tag)-album-scrolled1")
        for _ in 0..<4 { app.swipeUp(velocity: .fast) }
        sleep(3); shot("\(tag)-album-similar")
        for _ in 0..<6 { app.swipeDown(velocity: .fast) }
        sleep(2)
        let artist = env["CORAL_TEST_ARTIST"] ?? "Lenzman"
        app.buttons[artist].firstMatch.tap()
        sleep(4); shot("\(tag)-artist")
        if env["CORAL_TEST_PLAY"] != nil {
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)))
            sleep(2); shot("\(tag)-artist-mostplayed")
        }
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)))
        sleep(2); shot("\(tag)-artist-scrolled1")
        app.swipeUp(velocity: .fast); sleep(2); shot("\(tag)-artist-scrolled2")
        for _ in 0..<4 { app.swipeDown(velocity: .fast) }
        sleep(2)
        app.buttons["See discography"].firstMatch.tap()
        sleep(4); shot("\(tag)-disco")
        app.swipeUp(); sleep(2); shot("\(tag)-disco-scrolled")
        for _ in 0..<3 { app.swipeDown(velocity: .fast) }
        sleep(1)
        app.buttons["EPs"].firstMatch.tap(); sleep(2); shot("\(tag)-disco-eps")
        app.buttons["Show all releases"].firstMatch.tap(); sleep(1)
        app.buttons["Grid"].firstMatch.tap(); sleep(2); shot("\(tag)-disco-grid")
        app.buttons["List"].firstMatch.tap(); sleep(1)
    }
}
