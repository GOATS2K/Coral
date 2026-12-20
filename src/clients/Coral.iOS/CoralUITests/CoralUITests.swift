import XCTest

/// Drives the real app against a running Coral server. Configure with environment variables:
/// CORAL_TEST_SERVER, CORAL_TEST_USER, CORAL_TEST_PASSWORD, CORAL_TEST_SHOTS (folder for screenshots).
/// Against a server with no password (scripts/test-server.sh): CORAL_TEST_SERVER and CORAL_TEST_DEBUG_TOKEN.
/// The album comes from the library unless CORAL_TEST_ALBUM names one (TestLibrary).
private extension String { func repeated(_ n: Int) -> String { String(repeating: self, count: n) } }

final class CoralUITests: XCTestCase {
    /// Play no longer opens Now playing; tap the mini player.
    func openNowPlaying() {
        let mini = app.buttons["Open now playing"].firstMatch
        XCTAssertTrue(mini.waitForExistence(timeout: 10), "no mini player after Play")
        mini.tap()
        XCTAssertTrue(app.buttons["np-play"].waitForExistence(timeout: 10))
    }

    let env = ProcessInfo.processInfo.environment
    var app: XCUIApplication!
    var shots: URL?

    override func setUp() {
        continueAfterFailure = false
        shots = env["CORAL_TEST_SHOTS"].map { URL(fileURLWithPath: $0) }
        app = XCUIApplication()
        // CORAL_TEST_NO_RESET keeps the signed-in session from the previous run (for screenshot runs).
        app.launchArguments = env["CORAL_TEST_NO_RESET"] == nil ? ["-uitest-reset"] : []
        if let ao = env["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
        app.launch()
    }

    /// Experiment (test speed-up): end each test by terminating the app ourselves, so it doesn't get killed
    /// from outside after the test, which XCTest may treat as a crash to wait for.
    override func tearDown() {
        app?.terminate()
        super.tearDown()
    }

    /// Measures XCTest's own per-test overhead (launch and teardown) with nothing in between.
    func testLaunchOnly() {
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
    }

    func shot(_ name: String) {
        guard let shots else { return }
        let file = shots.appending(path: "\(name).png")
        do {
            try FileManager.default.createDirectory(at: shots, withIntermediateDirectories: true)
            try XCUIScreen.main.screenshot().pngRepresentation.write(to: file)
        } catch {
            XCTFail("Could not write screenshot \(file.path): \(error.localizedDescription)")
        }
    }

    /// Signs in and waits for a usable hub (see waitForHub). With no CORAL_TEST_PASSWORD but a token (the test server
    /// signs in without a password, scripts/test-server.sh), it starts the app in the debug session instead.
    /// Typing a password waits on what the sign-in screen shows, not a clock:
    /// - "Signing in" (the button while the request runs): keep waiting. CI sign-ins take 20 s and more.
    /// - the wrong-password error: a dropped keystroke (a secure field reads back empty), so retype the password.
    /// - "Sign in" again with no hub: the tap was lost or the request failed (timeout, server busy), so tap again.
    /// The screenshot tests reuse the session from an earlier run with CORAL_TEST_NO_RESET; otherwise they sign in.
    func signInUnlessKept() {
        if env["CORAL_TEST_NO_RESET"] == nil { signIn() }
    }

    func signIn() {
        if env["CORAL_TEST_PASSWORD"] == nil, let token = env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"],
           let server = env["CORAL_TEST_SERVER"] {
            app.terminate()
            app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
            app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
            app.launch()
            waitForHub()
            return
        }
        let server = app.textFields["server"]
        XCTAssertTrue(server.waitForExistence(timeout: 10))
        // enter() waits for the keyboard and checks the text took: a dropped key in the address is a "Can't reach".
        server.enter(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032", in: app)
        app.textFields["username"].enter(env["CORAL_TEST_USER"] ?? "tester", in: app)
        let password = env["CORAL_TEST_PASSWORD"] ?? ""
        let hub = app.buttons["Account"]
        let wrong = app.staticTexts["Username or password is incorrect"]
        let signInButton = app.buttons["Sign in"]   // "Signing in" (and disabled) while the request runs
        let signInError = app.staticTexts["signin-error"]
        var attempts = 0, lastTap = Date(), lastError: String?
        func submit(retype: Bool) {
            if retype { typePassword(password) }
            attempts += 1; lastTap = Date()
            signInButton.tap()
        }
        submit(retype: true)
        let deadline = Date().addingTimeInterval(180)
        while !hub.exists, Date() < deadline {
            let idle = signInButton.exists && signInButton.isEnabled
            if signInError.exists { lastError = signInError.label }
            if idle, attempts < 4 {
                if wrong.exists { submit(retype: true); continue }
                // Not signing in and no hub for 5 s since the last tap: the tap was lost or the sign-in failed.
                if Date().timeIntervalSince(lastTap) > 5 { print("sign-in attempt \(attempts) ended without the hub, trying again"); submit(retype: false); continue }
            }
            _ = hub.waitForExistence(timeout: 0.5)
        }
        if !hub.exists { shot("signin-failed"); print(app.debugDescription) }
        let shown = signInError.exists ? signInError.label : lastError
        XCTAssertTrue(hub.exists, "hub did not appear after \(attempts) sign-in attempts" + (shown.map { "; the app says: \($0)" } ?? "; no error shown"))
        XCTAssertTrue(server.waitForNonExistence(timeout: 5), "the sign-in screen stayed over the hub")
        waitForHub()
    }

    /// iOS's Save Password prompt, wherever it is (the app's own tree or SpringBoard's): taps Not Now if it's up.
    func dismissSavePassword() {
        for root in [app!, XCUIApplication(bundleIdentifier: "com.apple.springboard")] {
            let notNow = root.buttons["Not Now"]
            if notNow.exists, notNow.isHittable { notNow.tap() }
        }
    }

    /// Waits until the hub can be used: the keyboard is gone, the library is listed (Recently added) and the Search
    /// tab can be tapped.
    /// The library's first load can time out on a busy server; Home then shows the error and Try again
    /// which a user would tap, so the test taps it too.
    func waitForHub(timeout: TimeInterval = 90) {
        let recent = app.staticTexts["Recently added"]
        let tryAgain = app.buttons["Try again"]
        let search = app.buttons.matching(identifier: "Search")
        let deadline = Date().addingTimeInterval(timeout)
        let loadError = app.staticTexts["library-error"]
        var retries = 0, lastError: String?
        while Date() < deadline {
            if app.textFields["server"].exists { shot("signed-out"); XCTFail("signed out: the sign-in screen is showing"); return }
            dismissSavePassword()
            // The sign-in keyboard can still be sliding away: a tab tapped during that animation is lost.
            if recent.exists, !app.keyboards.firstMatch.exists,
               search.allElementsBoundByIndex.contains(where: { $0.isHittable }) { return }
            if loadError.exists { lastError = loadError.label }
            if tryAgain.exists, tryAgain.isHittable {
                retries += 1; print("Home couldn't load the library (\(lastError ?? "no message")), Try again (\(retries))")
                tryAgain.tap()
            }
            _ = recent.waitForExistence(timeout: 0.5)
        }
        shot("library-failed"); print(app.debugDescription)
        let shown = loadError.exists ? loadError.label : lastError
        XCTFail(recent.exists ? (app.keyboards.firstMatch.exists ? "the keyboard stayed up over the hub" : "no tappable Search tab on the hub")
                : "library did not load (Try again tapped \(retries) times)" + (shown.map { "; Home says: \($0)" } ?? "; no error shown"))
    }

    /// Opens the Search tab and returns its field. A tap that lands while the tab bar is still settling does
    /// nothing, so tap again until the field is there.
    @discardableResult
    func openSearch(timeout: TimeInterval = 30) -> XCUIElement {
        let field = app.textFields["Artists, albums, tracks"]
        let deadline = Date().addingTimeInterval(timeout)
        while !field.exists, Date() < deadline {
            tapButton("Search", timeout: max(1, deadline.timeIntervalSinceNow))
            _ = field.waitForExistence(timeout: 3)
        }
        if !field.exists { shot("no-search-field"); print(app.debugDescription) }
        XCTAssertTrue(field.exists, "search didn't open")
        return field
    }

    /// Searches for an album and returns its row (an album row or the Top result card). Each query runs one
    /// request; if it fails (the app shows the error) or is slow, enter the query again, which runs it again.
    func searchAlbum(_ name: String, timeout: TimeInterval = 45) -> XCUIElement {
        let field = openSearch()
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", name + " by", "Top result: " + name)).firstMatch
        let deadline = Date().addingTimeInterval(timeout)
        var tries = 0
        while !row.exists, Date() < deadline {
            tries += 1
            if tries > 1 { print("no \(name) in search after try \(tries - 1), searching again") }
            field.enter(name, in: app)
            _ = row.waitForExistence(timeout: min(15, max(1, deadline.timeIntervalSinceNow)))
        }
        if !row.exists { shot("no-search-result"); print(app.debugDescription) }
        XCTAssertTrue(row.exists, "no search result for \(name) after \(tries) searches")
        return row
    }

    /// Opens an album from search and waits for its page (its Play button). Taps the row again if the first tap
    /// was lost (the row is still there to tap after a few seconds).
    func openAlbum(_ name: String) {
        let row = searchAlbum(name)
        let play = app.buttons.matching(NSPredicate(format: "label == %@ OR label == %@", "Play " + name, "Pause " + name)).firstMatch
        let deadline = Date().addingTimeInterval(30)
        row.tap()
        while !play.waitForExistence(timeout: 5), Date() < deadline {
            if row.exists, row.isHittable { print("album page didn't open, tapping \(name) again"); row.tap() }
        }
        if !play.exists { shot("no-album-page"); print(app.debugDescription) }
        XCTAssertTrue(play.exists, "\(name)'s page didn't open")
    }

    /// Waits for an element, then taps it. Fails with the element's description if it never comes.
    func tapWhenReady(_ element: XCUIElement, timeout: TimeInterval = 10, _ what: String) {
        if !element.waitForExistence(timeout: timeout) { shot("missing"); print(app.debugDescription) }
        XCTAssertTrue(element.exists, "no \(what)")
        element.tap()
    }

    /// Taps the last item of a context menu. A menu taller than its space scrolls, and XCUITest still counts an item
    /// below the visible part as hittable: on the CI VM the track menu ended at y 612 with Remove from playlist at
    /// 611–679, and the tap closed the menu instead. Scrolling the menu to its end first brings the item into view.
    func tapLastMenuItem(_ element: XCUIElement, _ what: String) {
        if !element.waitForExistence(timeout: 10) { shot("missing"); print(app.debugDescription) }
        XCTAssertTrue(element.exists, "no \(what)")
        let menu = app.collectionViews.containing(NSPredicate(format: "label == %@", element.label)).firstMatch
        if menu.exists { menu.swipeUp() }
        element.tap()
    }

    /// Taps the first button with this label that can be tapped. On a fresh simulator the first match is
    /// sometimes a copy that isn't on screen (hit point {-1,-1}), so `firstMatch.tap()` silently does nothing.
    /// `byLabel` matches the label: the system Back button's identifier is "chevron.left".
    func tapButton(_ label: String, timeout: TimeInterval = 10, byLabel: Bool = false) {
        let matches = byLabel ? app.buttons.matching(NSPredicate(format: "label == %@", label))
                              : app.buttons.matching(identifier: label)
        let deadline = Date().addingTimeInterval(timeout)
        repeat {
            // iOS's "Save Password?" prompt can come up seconds after sign-in and cover everything.
            if app.buttons["Not Now"].exists { app.buttons["Not Now"].tap() }
            dismissSwipeTypingTip()
            if let b = matches.allElementsBoundByIndex.first(where: { $0.exists && $0.isHittable }) { b.tap(); return }
            _ = matches.firstMatch.waitForExistence(timeout: 0.25)
        } while Date() < deadline
        shot("no-tappable-" + label)
        print(app.debugDescription)
        XCTFail("no tappable \"\(label)\" button")
    }

    /// Taps the page bar's back button ("Back to <previous page>") that is on screen.
    func tapBack(timeout: TimeInterval = 10) {
        let back = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to '"))
        let deadline = Date().addingTimeInterval(timeout)
        repeat {
            if let b = back.allElementsBoundByIndex.first(where: { $0.exists && $0.isHittable }) { b.tap(); return }
            _ = back.firstMatch.waitForExistence(timeout: 0.25)
        } while Date() < deadline
        shot("no-tappable-back")
        XCTFail("no tappable back button")
    }

    /// The keyboard's one-time swipe typing tip ("Speed up your typing…" with Continue) covers the keyboard, its
    /// Search key included. A fresh simulator shows it at some point after a few keyboards (CI, testTrackRadio).
    func dismissSwipeTypingTip() {
        let tip = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Speed up your typing'")).firstMatch
        if tip.exists, app.buttons["Continue"].exists { app.buttons["Continue"].tap() }
    }

    /// Waits until one of two elements exists; returns it, or nil on timeout.
    func waitForEither(_ a: XCUIElement, _ b: XCUIElement, timeout: TimeInterval) -> XCUIElement? {
        let deadline = Date().addingTimeInterval(timeout)
        while Date() < deadline {
            if a.exists { return a }
            if b.exists { return b }
            _ = a.waitForExistence(timeout: 0.25)
        }
        return nil
    }

    /// Clears the password field and types the password, once the keyboard is up (keys sent before it are dropped).
    func typePassword(_ pw: String) {
        let f = app.secureTextFields["password"]
        f.tap()
        _ = app.keyboards.firstMatch.waitForExistence(timeout: 5)
        f.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: pw.count * 2 + 4))
        f.typeText(pw)
    }

    /// Play on against a pretend second device, "saturn" (a SignalR client the test steers through a command
    /// file). Local only: needs CORAL_TEST_FAKE_DIR (the fake's work folder), CORAL_TEST_DEBUG_TOKEN (a native iOS
    /// session on CORAL_TEST_SERVER) and CORAL_TEST_DEBUG_ALBUM. Ends with saturn quitting.
    func testPlayOn() throws {
        guard let dir = env["CORAL_TEST_FAKE_DIR"], let token = env["CORAL_TEST_DEBUG_TOKEN"], let album = env["CORAL_TEST_DEBUG_ALBUM"],
              let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs the fake Play on device") }
        let cmd = URL(fileURLWithPath: dir).appending(path: "cmd"), logFile = URL(fileURLWithPath: dir).appending(path: "log")
        func fake(_ line: String) {
            let h = try! FileHandle(forWritingTo: cmd); h.seekToEndOfFile(); h.write(Data((line + "\n").utf8)); try? h.close()
        }
        func log() -> [Substring] { ((try? String(contentsOf: logFile, encoding: .utf8)) ?? "").split(separator: "\n") }
        /// Waits for the fake to log a line containing `text` after line `from`.
        func saturnLogs(_ text: String, from: Int, timeout: TimeInterval = 10) -> Bool {
            let deadline = Date().addingTimeInterval(timeout)
            while Date() < deadline {
                if log().dropFirst(from).contains(where: { $0.contains(text) }) { return true }
                _ = app.wait(for: .runningForeground, timeout: 0.3)
            }
            return false
        }
        func banner(_ prefix: String) -> XCUIElement {
            app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch
        }
        app.terminate()
        app.launchArguments = ["-autoplay-album", album] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 20), "nothing played")
        app.buttons["Open now playing"].tap()
        XCTAssertTrue(app.buttons["np-play"].waitForExistence(timeout: 10))

        // The Play on sheet: this iPhone (ticked), then saturn.
        app.buttons["Play on"].tap()
        XCTAssertTrue(app.buttons["saturn"].waitForExistence(timeout: 5), "saturn isn't in Play on")
        shot("play-on-menu")
        var mark = log().count
        app.buttons["saturn"].tap()
        let pill = app.buttons["Playing on saturn. Change where music plays"]
        XCTAssertTrue(pill.waitForExistence(timeout: 10), "no saturn pill after Play on saturn")
        XCTAssertTrue(saturnLogs("TakeOver play true", from: mark), "saturn wasn't asked to take over")
        shot("play-on-menu-elsewhere")
        app.closePlayOn()
        shot("play-on-playing-elsewhere")

        // Playing elsewhere: the controls drive saturn.
        mark = log().count
        app.buttons["np-play"].tap()
        XCTAssertTrue(saturnLogs(#""kind":"Pause""#, from: mark), "Pause didn't reach saturn")
        XCTAssertTrue(app.buttons["np-play"].wait(for: \.label, toEqual: "Play", timeout: 5), "the play button didn't follow saturn")
        mark = log().count
        app.buttons["np-play"].tap()
        XCTAssertTrue(saturnLogs(#""kind":"Play""#, from: mark), "Play didn't reach saturn")
        app.buttons["Close player"].tap()
        let mini = app.buttons["Second Tone, playing on saturn"].exists ? app.buttons["Second Tone, playing on saturn"]
            : app.buttons.matching(NSPredicate(format: "label ENDSWITH ', playing on saturn'")).firstMatch
        XCTAssertTrue(mini.waitForExistence(timeout: 5), "the mini player doesn't say saturn")
        shot("play-on-mini-elsewhere")

        // Back to this iPhone.
        mini.tap()
        XCTAssertTrue(pill.waitForExistence(timeout: 5))
        pill.tap()
        mark = log().count
        tapButton("This iPhone")
        XCTAssertTrue(saturnLogs("Stop", from: mark), "saturn wasn't stopped")
        XCTAssertTrue(app.buttons["Play on"].waitForExistence(timeout: 10), "the pill stayed after This iPhone")
        app.closePlayOn()

        // Transfer failed: saturn doesn't answer.
        fake("deaf")
        app.buttons["Play on"].tap()
        app.buttons["saturn"].tap()
        // Connecting: the spinner on saturn's row while it doesn't answer.
        XCTAssertTrue(app.descendants(matching: .any)["Connecting to saturn"].waitForExistence(timeout: 3), "no connecting spinner")
        shot("play-on-connecting")
        XCTAssertTrue(banner("Couldn’t play on saturn").waitForExistence(timeout: 15), "no Couldn't play banner")
        // Transfer failed: the sheet closes so the banner isn't under it.
        XCTAssertTrue(app.staticTexts["play-on-title"].waitForNonExistence(timeout: 3), "Play on stayed open after the failure")
        shot("play-on-transfer-failed")
        fake("deaf off")

        // Went offline: saturn plays, then quits; after the server's 20 s grace the phone offers Play here.
        app.buttons["Play on"].tap()
        app.buttons["saturn"].tap()
        XCTAssertTrue(pill.waitForExistence(timeout: 10))
        app.closePlayOn()
        // A whole-request problem for another reason than NotDownloaded: one line.
        fake("problem none")
        XCTAssertTrue(banner("Couldn’t play this on saturn").waitForExistence(timeout: 10), "no whole-request problem banner")
        shot("play-on-problem")
        fake("quit")
        XCTAssertTrue(banner("saturn went offline").waitForExistence(timeout: 40), "no went offline banner")
        shot("play-on-went-offline")
        // It stays when its text is tapped.
        banner("saturn went offline").tap()
        XCTAssertTrue(app.buttons["Play here"].exists, "tapping went offline dismissed it")
        app.buttons["Play here"].tap()
        XCTAssertTrue(app.buttons["Play on"].waitForExistence(timeout: 5))
        XCTAssertTrue(app.buttons["np-play"].wait(for: \.label, toEqual: "Pause", timeout: 10), "Play here didn't play")
        shot("play-on-played-here")

        // The Play on sheet alone: nobody else online.
        app.buttons["Play on"].tap()
        XCTAssertTrue(app.staticTexts["Open Coral on another device to play there."].waitForExistence(timeout: 5), "no alone line")
        shot("play-on-alone")
    }

    /// Settings › About: the App and Server rows show "0.2.0 · <commit> · <date>". Then the same session pointed
    /// at a port with nothing on it: the Server row reads Offline. Needs a debug session.
    func testAboutShowsVersions() throws {
        guard env["CORAL_TEST_DEBUG_TOKEN"] != nil, env["CORAL_TEST_SERVER"] != nil else { throw XCTSkip("needs a debug session") }
        let row = { (title: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", title + ", ")).firstMatch }
        func openAbout() {
            tapButton("Account", timeout: 20)
            app.swipeUp()
            XCTAssertTrue(row("App").waitForExistence(timeout: 10), "no App row in About")
        }
        try debugLaunch(offline: false)
        openAbout()
        let version = NSPredicate(format: "label MATCHES %@", "Server, [0-9]+\\.[0-9]+\\.[0-9]+( · [0-9a-f]{7} · [0-9]{1,2} [A-Z][a-z]{2} [0-9]{4})?")
        wait(for: [expectation(for: version, evaluatedWith: row("Server"))], timeout: 15)
        XCTAssertTrue(row("App").label.range(of: "^App, [0-9]+\\.[0-9]+\\.[0-9]+", options: .regularExpression) != nil, row("App").label)
        shot("about")

        // Nothing listens on this port.
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_DEAD_SERVER"] ?? "http://127.0.0.1:9"
        app.launch()
        openAbout()
        wait(for: [expectation(for: NSPredicate(format: "label == 'Server, Offline'"), evaluatedWith: row("Server"))], timeout: 40)
        shot("about-offline")
    }

    /// This iPhone's row in Sessions opens Rename; the new name shows in Sessions. Ends by
    /// clearing the name, which goes back to the one it signed in with.
    func testRenameDevice() {
        if let theme = env["CORAL_TEST_THEME"] {
            app.terminate(); app.launchArguments = ["-uitest-reset", "-theme", theme]; app.launch()
        }
        signIn()
        tapButton("Account")
        let any = { (p: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", p)).firstMatch }
        XCTAssertTrue(any("Sessions").waitForExistence(timeout: 10))
        any("Sessions").tap()
        let mine = app.buttons.matching(NSPredicate(format: "label ENDSWITH ', iOS app, now. Rename'")).firstMatch
        XCTAssertTrue(mine.waitForExistence(timeout: 10), "no This iPhone row to rename")
        mine.tap()
        let field = app.textFields["Name"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        shot("rename-device")
        app.buttons["Clear"].tap()
        field.typeText("Kitchen iPhone")
        app.buttons["Save"].tap()
        let renamed = app.buttons["Kitchen iPhone, iOS app, now. Rename"]
        XCTAssertTrue(renamed.waitForExistence(timeout: 10), "Sessions doesn't show the new name")
        shot("rename-device-sessions")
        renamed.tap()
        XCTAssertTrue(app.buttons["Clear"].waitForExistence(timeout: 5))
        app.buttons["Clear"].tap()
        app.buttons["Save"].tap()
        XCTAssertTrue(mine.waitForExistence(timeout: 10))
        XCTAssertFalse(renamed.exists, "clearing the name didn't restore it")
    }

    /// Screenshots: an album hero (the page bar over the cover) in the session given by CORAL_TEST_DEBUG_TOKEN.
    func testShotsAlbumHero() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        let album = try albumToPlay()
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        tapButton("Search", timeout: 20)
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(album, in: app)
        let hit = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", album + " by", "Top result: " + album)).firstMatch
        XCTAssertTrue(hit.waitForExistence(timeout: 10))
        hit.tap()
        XCTAssertTrue(app.buttons["More options"].firstMatch.waitForExistence(timeout: 10))
        shot("album-hero")
    }

    /// Screenshots of the top bars over the album page and Now playing (task 357), in the session given by
    /// CORAL_TEST_DEBUG_TOKEN. CORAL_TEST_DEBUG_ALBUM (an id) plays at launch; its page is opened by name from search.
    func testShotsTopBars() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"], let id = env["CORAL_TEST_DEBUG_ALBUM"],
              let album = env["CORAL_TEST_ALBUM"] else { throw XCTSkip("needs a debug session and an album") }
        app.terminate()
        app.launchArguments = ["-autoplay-album", id] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        openAlbum(album)
        // Played from the page, so the queue carries the album's cover (autoplay can start before the library loads).
        app.buttons["Play " + album].firstMatch.tap()
        sleep(2)
        shot("album")
        app.swipeUp()
        sleep(1)
        shot("album-scrolled")
        openNowPlaying()
        sleep(2)
        shot("now-playing")
        app.buttons["np-more"].tap()
        sleep(1)
        shot("now-playing-more")
        app.buttons["Close options"].firstMatch.tap()
        sleep(1)
        app.buttons["Play on"].firstMatch.tap()
        sleep(2)
        shot("now-playing-play-on")
        app.closePlayOn()
        sleep(1)
        app.swipeUp()
        sleep(1)
        shot("now-playing-scrolled")
    }

    /// Track radio (task 121), in the session given by CORAL_TEST_DEBUG_TOKEN. CORAL_TEST_RADIO_TRACK has sound
    /// analysis and similar tracks on other albums (else one from the library); CORAL_TEST_RADIO_NONE has none (the
    /// server answers 404).
    func testTrackRadio() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        // A track with no radio is exact content: never the library pick.
        guard let none = env["CORAL_TEST_RADIO_NONE"] else {
            throw XCTSkip("Needs CORAL_TEST_RADIO_NONE. Every track in this library has a radio.")
        }
        let seed = try TestLibrary.radioTrack(env)
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        if let ao = env["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
        app.launch()
        let loaded = app.staticTexts["Recently added"].waitForExistence(timeout: 20)
        shot("radio-launch")
        XCTAssertTrue(loaded, "the library didn't load")

        // No similar tracks: the queue stays empty and the notice says so.
        openTrackMenu(none)
        tapButton("Start radio", timeout: 5)
        XCTAssertTrue(app.staticTexts["No similar tracks yet"].waitForExistence(timeout: 10), "no 404 notice")
        shot("radio-no-similar")
        XCTAssertFalse(app.buttons["Open now playing"].exists, "the queue changed")

        // Start radio in the track menu: after Add to queue.
        openTrackMenu(seed)
        let items = app.buttons.allElementsBoundByIndex.map(\.label)
        let queue = items.firstIndex(of: "Add to queue"), radio = items.firstIndex(of: "Start radio")
        XCTAssertNotNil(radio, "no Start radio in the track menu")
        if let queue, let radio { XCTAssertEqual(radio, queue + 1, "Start radio isn't right after Add to queue") }
        shot("radio-menu")
        tapButton("Start radio", timeout: 5)
        // Search keeps the keyboard up over the mini player; leave search first.
        tapButton("Cancel", timeout: 5)
        openNowPlaying()
        // Now playing on a radio: Playing from under Up next; it opens the playing track's album.
        let from = app.buttons["Playing from \(seed) radio"]
        for _ in 0..<4 where !(from.exists && from.isHittable) { app.swipeUp() }
        XCTAssertTrue(from.waitForExistence(timeout: 5), "no Playing from line")
        shot("radio-now-playing")
        from.tap()
        XCTAssertTrue(app.buttons["More options"].firstMatch.waitForExistence(timeout: 10), "the album didn't open")
        shot("radio-album")
    }

    /// Start radio offline (as desktop, #120): offline, Start radio stays in the menu and
    /// tappable; a tap shows the offline banner and leaves the queue alone. The seed's album is opened online first,
    /// so offline search finds the track in the library saved on the phone.
    func testTrackRadioOffline() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        let seed = try TestLibrary.radioTrack(env)
        func launch(offline: Bool) {
            app.terminate()
            app.launchArguments = (offline ? ["-uitest-offline"] : []) + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
            app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
            app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
            if let ao = env["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
            app.launch()
        }
        launch(offline: false)
        XCTAssertTrue(app.staticTexts["Recently added"].waitForExistence(timeout: 20), "the library didn't load")
        openTrackMenu(seed)
        tapButton("Go to album", timeout: 5)
        XCTAssertTrue(app.buttons["More options"].firstMatch.waitForExistence(timeout: 10), "the album didn't open")

        launch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "no Offline pill")
        openTrackMenu(seed)
        XCTAssertTrue(app.buttons["Start radio"].waitForExistence(timeout: 5), "no Start radio offline")
        shot("radio-menu-offline")
        tapButton("Start radio", timeout: 5)
        XCTAssertTrue(app.staticTexts["You’re offline"].waitForExistence(timeout: 5), "no offline banner")
        XCTAssertTrue(app.staticTexts["You can start a radio when you’re back online."].exists, "wrong offline detail")
        shot("radio-offline-banner")
        XCTAssertFalse(app.buttons["Open now playing"].exists, "the queue changed offline")
    }

    /// Searches for a track and opens its ··· menu.
    func openTrackMenu(_ title: String) {
        let field = app.textFields["Artists, albums, tracks"]
        // Search may be open already (a second track): its tab button then sits under the keyboard, and "Search"
        // would only match the keyboard's Search key.
        if !(field.exists && field.isHittable) { tapButton("Search", timeout: 20) }
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(title, in: app)
        // A lone match shows as the Top result card, which has no ··· menu; the Tracks scope lists it as a row.
        tapButton("Tracks", timeout: 10)
        // Offline, search starts on Downloaded only.
        if app.buttons["Show everything"].waitForExistence(timeout: 2) { app.buttons["Show everything"].tap() }
        tapButton("More options for \(title)", timeout: 10)
    }

    /// The Discography: every type by default in sections; a chip filters to one, ✕ returns to all.
    func testDiscographyAllTypes() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        // An artist with every release type: never the library pick.
        let artist = env["CORAL_TEST_DISCOGRAPHY_ARTIST"] ?? "Coral Test Artist"
        if env["CORAL_TEST_DISCOGRAPHY_ARTIST"] == nil, try !TestLibrary.hasArtist(artist, env) {
            throw XCTSkip("Needs Coral Test Artist from the scratch library. Set CORAL_TEST_DISCOGRAPHY_ARTIST for another artist.")
        }
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        tapButton("Search", timeout: 20)
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(artist, in: app)
        // The artist can be the top result ("Top result: X, Artist") or a row ("X, Artist").
        let hit = app.descendants(matching: .any).matching(NSPredicate(format: "label == %@ OR label == %@", "\(artist), Artist", "Top result: \(artist), Artist")).firstMatch
        XCTAssertTrue(hit.waitForExistence(timeout: 10), "no search result for \(artist)")
        hit.tap()
        XCTAssertTrue(app.buttons["More options"].firstMatch.waitForExistence(timeout: 10), "the artist page didn't open")
        app.buttons["More options"].firstMatch.tap()
        tapButton("Discography", timeout: 5)
        let sections = ["EPs", "Singles", "Featured in", "Remixer in", "Appears in"]
        XCTAssertTrue(app.staticTexts["Featured in"].waitForExistence(timeout: 10), "others aren't shown by default")
        shot("discography-all")
        for title in sections { XCTAssertTrue(app.buttons[title].exists, "no \(title) chip") }
        XCTAssertFalse(app.buttons["All"].exists, "there's no All chip")
        app.swipeUp()
        shot("discography-scrolled")
        app.swipeDown()
        app.buttons["Featured in"].tap()
        XCTAssertTrue(app.buttons["Show all releases"].waitForExistence(timeout: 5))
        XCTAssertFalse(app.staticTexts["Singles"].exists, "the filter left other sections")
        // The back button still names the artist while a chip is picked.
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "Back to \(artist)")).firstMatch.exists, "the back title changed with the filter")
        shot("discography-featured")
        app.buttons["Show all releases"].tap()
        XCTAssertTrue(app.buttons["Singles"].waitForExistence(timeout: 5))
    }

    /// A restored session fetches the server's album list at launch instead of keeping last launch's saved one
    /// (stale ids broke covers after a rescan regrouped albums). Check the app log for two "library loaded" lines.
    func testLibraryRefreshAtLaunch() throws {
        if !app.buttons["Account"].firstMatch.waitForExistence(timeout: 10) { signIn() }
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20), "not signed in")
        app.terminate()
        app.launchArguments = [] // no -uitest-reset: keep the session, as a normal launch does
        app.launch()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20), "the session wasn't restored")
        shot("refresh-relaunch")
    }

    /// Every artist the server lists, each with the server's release count (all roles, all types).
    /// Needs a server that lists artists with their release counts, and the scratch data.
    func testArtistReleaseCount() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        guard try TestLibrary.hasArtist("Coral Test Artist", env) else { throw XCTSkip("Needs Coral Test Artist from the scratch library.") }
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        tapButton("Artists", timeout: 20)
        XCTAssertTrue(app.buttons["Coral Test Artist, 8 releases"].waitForExistence(timeout: 10), "Coral Test Artist doesn't read 8 releases")
        XCTAssertTrue(app.buttons["Akemi Fox, 1 release"].exists, "Akemi Fox doesn't read 1 release")
        XCTAssertFalse(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Appears on'")).firstMatch.exists, "an Appears on line is left")
        shot("artists-release-counts")
        let guest = app.buttons["The Kinetic Harbour Orchestra, 1 release"]
        for _ in 0..<4 where !guest.exists { app.swipeUp() }
        XCTAssertTrue(guest.waitForExistence(timeout: 5), "a featured-only artist isn't listed")
        shot("artists-guest")
    }

    /// Offline artist pages come from what's downloaded, like offline search: Juno Park is only credited on a track
    /// of the Summer Sampler compilation, so the page lists it under "Appears in"; Charli Brix is Glass Hours' album
    /// artist, so it's under Releases. Needs the scratch data (5042) and a debug session.
    /// A debug session (CORAL_DEBUG_TOKEN), online or forced offline, in CORAL_TEST_THEME.
    private func debugLaunch(offline: Bool) throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        app.terminate()
        app.launchArguments = (offline ? ["-uitest-offline"] : []) + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
    }

    private func searchHit(_ text: String, prefix: String) -> XCUIElement {
        let field = app.textFields["Artists, albums, tracks"]
        tapButton("Search", timeout: 20)
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(text, in: app)
        let hit = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", prefix, "Top result: " + text)).firstMatch
        XCTAssertTrue(hit.waitForExistence(timeout: 10), "no search result for \(text)")
        return hit
    }

    /// Online: downloads whole albums (Summer Sampler and Glass Hours on the scratch data), waiting for each.
    private func downloadAlbums(_ albums: [String]) throws {
        try TestLibrary.requireAlbums(albums, env)
        try debugLaunch(offline: false)
        for album in albums {
            searchHit(album, prefix: album).tap()
            let more = app.buttons["More options"].firstMatch
            XCTAssertTrue(more.waitForExistence(timeout: 10))
            more.tap()
            let download = app.buttons["Download"].firstMatch
            if download.waitForExistence(timeout: 3) {
                download.tap()
                if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
                // Done when the album's menu offers Remove download.
                var done = false
                for _ in 0..<15 where !done {
                    XCTAssertTrue(more.waitForExistence(timeout: 5))
                    more.tap()
                    done = app.buttons["Remove download"].waitForExistence(timeout: 2)
                    app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
                    if !done { _ = app.buttons["Remove download"].waitForExistence(timeout: 2) }
                }
                XCTAssertTrue(done, "\(album) didn't finish downloading")
            } else {
                app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()  // already downloaded
            }
        }
    }

    /// Offline, "Downloaded only" is on by default (its own setting), Home keeps only downloaded items, and
    /// turning the filter off offline is remembered offline without touching the online setting.
    func testOfflineDownloadedOnlyByDefault() throws {
        try downloadAlbums(["Summer Sampler", "Glass Hours"])
        // "New playlist" (on the Playlists page next door) is greyed offline by design: count music only.
        let greyed = app.descendants(matching: .any).matching(NSPredicate(format: "value == 'Not downloaded' AND label != 'New playlist'"))
        let sort = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Sort:'")).firstMatch
        func albumsTab() {
            tapButton("Albums", timeout: 20)
            XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Summer Sampler'")).firstMatch.waitForExistence(timeout: 10), "Summer Sampler isn't on the Albums tab")
        }
        func toggleDownloadedOnly() {
            XCTAssertTrue(sort.waitForExistence(timeout: 5)); sort.tap()
            let item = app.buttons["Downloaded only"].firstMatch
            XCTAssertTrue(item.waitForExistence(timeout: 5)); item.tap()
            _ = item.waitForNonExistence(timeout: 3)
        }

        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "not offline")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Summer Sampler'")).firstMatch.waitForExistence(timeout: 10), "Home offline lost the downloaded album")
        XCTAssertEqual(greyed.count, 0, "Home offline shows albums that aren't downloaded")
        shot("offline-downloaded-only-home")
        albumsTab()
        XCTAssertTrue(app.buttons["Offline"].firstMatch.exists, "the app went back online")
        XCTAssertFalse(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Long Night'")).firstMatch.exists, "offline Albums lists an album that isn't downloaded")
        XCTAssertEqual(greyed.count, 0, "offline Albums isn't downloaded-only by default: \(greyed.allElementsBoundByIndex.map(\.label))")
        shot("offline-downloaded-only-albums")
        toggleDownloadedOnly()
        XCTAssertTrue(greyed.firstMatch.waitForExistence(timeout: 5), "turning Downloaded only off offline doesn't show everything greyed")

        try debugLaunch(offline: false)
        albumsTab()
        XCTAssertEqual(greyed.count, 0, "online, the Albums tab greys albums")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Long Night'")).firstMatch.exists, "online Albums picked up the offline filter")

        try debugLaunch(offline: true)
        albumsTab()
        XCTAssertTrue(greyed.firstMatch.waitForExistence(timeout: 5), "the offline choice wasn't remembered")
        toggleDownloadedOnly()  // back to the default
        XCTAssertTrue(greyed.firstMatch.waitForNonExistence(timeout: 5), "Downloaded only didn't turn back on")
    }

    func testOfflineArtistFromDownloads() throws {
        try downloadAlbums(["Summer Sampler", "Glass Hours"])
        try debugLaunch(offline: true)
        func search(_ text: String, prefix: String) -> XCUIElement { searchHit(text, prefix: prefix) }
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "not offline")
        search("Juno Park", prefix: "Juno Park").tap()
        XCTAssertTrue(app.staticTexts["Appears in"].waitForExistence(timeout: 10), "a track-only artist has no Appears in offline")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Summer Sampler'")).firstMatch.exists, "the compilation isn't listed")
        XCTAssertFalse(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'This artist isn’t downloaded'")).firstMatch.exists, "the page says the artist isn't downloaded")
        shot("offline-artist-appears-in")
        XCTAssertTrue(app.buttons["Play Juno Park"].firstMatch.isEnabled, "Play is off for a track-only artist")
        // See all works offline and opens the Discography on Appears in.
        app.buttons["See all Appears in"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Discography"].waitForExistence(timeout: 5), "See all didn't open the Discography offline")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Summer Sampler'")).firstMatch.waitForExistence(timeout: 5), "the offline Discography doesn't list the compilation")
        XCTAssertFalse(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'This artist isn’t downloaded'")).firstMatch.exists, "the Discography says the artist isn't downloaded")
        shot("offline-artist-discography")

        search("Charli Brix", prefix: "Charli Brix").tap()
        XCTAssertTrue(app.staticTexts["Releases"].waitForExistence(timeout: 10), "the album artist has no Releases offline")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Glass Hours'")).firstMatch.exists, "Glass Hours isn't listed")
        shot("offline-artist-releases")
    }

    /// An untagged disc (0) is disc 1, so an album on discs 0 and 1 has no disc headers. Needs a fixture where
    /// Glass Hours' "Glass 3" is on disc 1 and the rest are untagged.
    func testUntaggedDiscIsDiscOne() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        try TestLibrary.requireAlbums(["Glass Hours"], env)
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        tapButton("Search", timeout: 20)
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter("Glass Hours", in: app)
        let hit = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", "Glass Hours", "Top result: Glass Hours")).firstMatch
        XCTAssertTrue(hit.waitForExistence(timeout: 10), "no search result for Glass Hours")
        hit.tap()
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Glass 3'")).firstMatch.waitForExistence(timeout: 10), "the album's tracks didn't load")
        XCTAssertFalse(app.staticTexts["Disc 0"].exists, "an untagged disc shows a Disc 0 header")
        XCTAssertFalse(app.staticTexts["Disc 1"].exists, "discs 0 and 1 are split into two")
        shot("untagged-disc-album")
    }

    /// On a compilation, "Various Artists" is plain text and the album menu has no Go to for it.
    func testVariousArtistsNotALink() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        try TestLibrary.requireAlbums(["Summer Sampler"], env)
        app.terminate()
        app.launchArguments = env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? []
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        tapButton("Search", timeout: 20)
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter("Summer Sampler", in: app)
        let hit = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", "Summer Sampler", "Top result: Summer Sampler")).firstMatch
        XCTAssertTrue(hit.waitForExistence(timeout: 10), "no search result for the compilation")
        hit.tap()
        let line = app.staticTexts["Various Artists"].firstMatch
        XCTAssertTrue(line.waitForExistence(timeout: 10), "the compilation's artist line is missing")
        XCTAssertFalse(app.buttons["Various Artists"].exists, "Various Artists is a button")
        // The 24-second album reads "24 sec", spoken "24 seconds", never "0 min".
        XCTAssertTrue(app.staticTexts["2022 · 6 tracks · 24 sec"].waitForExistence(timeout: 5), "the header doesn't read 24 sec")
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS '6 tracks · 24 seconds'")).firstMatch.exists, "VoiceOver doesn't read 24 seconds")
        shot("compilation-album")
        app.buttons["More options"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Add to playlist"].firstMatch.waitForExistence(timeout: 5) || app.buttons.matching(NSPredicate(format: "label CONTAINS 'ownload'")).firstMatch.waitForExistence(timeout: 5), "the album menu didn't open")
        XCTAssertFalse(app.buttons["Go to Various Artists"].exists, "the album menu goes to Various Artists")
        shot("compilation-menu")
    }

    /// Screenshots of the dark glass surfaces outside the Wash (segment, Playlists, Settings' Done, Downloads, Queue).
    func testShotsGlassSurfaces() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"], let album = env["CORAL_TEST_DEBUG_ALBUM"] else {
            throw XCTSkip("needs a debug session")
        }
        app.terminate()
        app.launchArguments = ["-autoplay-album", album] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        let any = { (label: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label == %@", label)).firstMatch }
        tapButton("Albums", timeout: 20)
        XCTAssertTrue(app.buttons["Grid"].firstMatch.waitForExistence(timeout: 10))
        shot("glass-albums")
        tapButton("Playlists")
        XCTAssertTrue(any("Favourites").waitForExistence(timeout: 10))
        shot("glass-playlists")
        tapButton("Account")
        XCTAssertTrue(app.buttons["Done"].firstMatch.waitForExistence(timeout: 10))
        shot("glass-settings")
        any("Downloads").tap()
        XCTAssertTrue(app.navigationBars["Downloads"].waitForExistence(timeout: 10))
        shot("glass-downloads")
        app.navigationBars.buttons.firstMatch.tap()
        app.buttons["Done"].firstMatch.tap()
        openNowPlaying()
        app.swipeUp()
        let seeAll = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "See all")).firstMatch
        XCTAssertTrue(seeAll.waitForExistence(timeout: 10))
        seeAll.tap()
        XCTAssertTrue(any("Shuffle").waitForExistence(timeout: 10))
        shot("glass-queue")
    }

    /// Now playing's ··· has Add to playlist, which opens the sheet for the playing track.
    func testNowPlayingAddToPlaylist() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"], let album = env["CORAL_TEST_DEBUG_ALBUM"] else {
            throw XCTSkip("needs a debug session")
        }
        app.terminate()
        app.launchArguments = ["-autoplay-album", album] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        openNowPlaying()
        app.buttons["np-more"].tap()
        let add = app.buttons["Add to playlist"]
        XCTAssertTrue(add.waitForExistence(timeout: 5), "no Add to playlist in More options")
        XCTAssertFalse(app.buttons["Play next"].exists, "Play next shouldn't be in Now playing's menu")
        shot("now-playing-menu")
        add.tap()
        XCTAssertTrue(app.staticTexts["New playlist"].waitForExistence(timeout: 5), "the Add to playlist sheet didn't open")
        shot("now-playing-add-to-playlist")
        app.swipeDown(velocity: .fast)
        // The fixture's tracks are 20 s: pause so the menu stays on the same track while it downloads.
        if app.buttons["np-play"].label == "Pause" { app.buttons["np-play"].tap() }
        // Download: the playing track only; then Remove download.
        XCTAssertTrue(app.buttons["np-more"].waitForExistence(timeout: 5))
        app.buttons["np-more"].tap()
        let menuButton = { (label: String) in self.app.buttons.matching(NSPredicate(format: "label == %@", label)).firstMatch }
        if menuButton("Remove download").waitForExistence(timeout: 3) {
            menuButton("Remove download").tap()
            app.buttons["np-more"].tap()
        }
        XCTAssertTrue(menuButton("Download").waitForExistence(timeout: 5), "no Download in More options")
        menuButton("Download").tap()
        if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
        // Wait until the track is on the phone: the menu then offers Remove download.
        let deadline = Date().addingTimeInterval(60)
        var downloaded = false
        while !downloaded, Date() < deadline {
            app.buttons["np-more"].tap()
            downloaded = menuButton("Remove download").waitForExistence(timeout: 2)
            if !downloaded { app.buttons["Close options"].firstMatch.tap(); _ = menuButton("Download").waitForNonExistence(timeout: 2) }
        }
        XCTAssertTrue(downloaded, "the track didn't download")
        shot("now-playing-menu-downloaded")
        menuButton("Remove download").tap()
    }

    /// A lapsed access token is renewed with the refresh token, without signing out.
    func testStaleTokenRefreshes() throws {
        // The debug session has no refresh token: this needs a session signed in with a password.
        guard env["CORAL_TEST_PASSWORD"] != nil else { throw XCTSkip("Needs CORAL_TEST_PASSWORD. The test server has no password.") }
        signIn()
        app.terminate()
        app.launchArguments = ["-uitest-stale-token"]
        app.launch()
        // Refreshed: the library loads with the new token. Signed out: waitForHub fails on the sign-in screen.
        waitForHub()
        XCTAssertFalse(app.textFields["server"].exists, "signed out instead of refreshing")
        shot("refresh-hub")
    }

    /// The bugs from the user's screenshots: an artist opened from search stays open; picking another
    /// track while one plays keeps the playing state; More like this has no tracks from the playing album and
    /// every row has a ··· menu.
    func testScreenshotBugs() throws {
        signIn()
        let artist = try albumArtist()
        let albumName = try albumToPlay()
        // Search from the Artists tab, open the artist from Top result.
        tapButton("Artists"); sleep(2)
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(artist, in: app)
        let top = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Top result: " + artist)).firstMatch
        XCTAssertTrue(top.waitForExistence(timeout: 10))
        top.tap()
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.waitForExistence(timeout: 10), "the artist page didn't open")
        sleep(3); shot("bug-artist")
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.exists, "the artist page closed again")

        // Play the album, then pick another track while it plays.
        tapButton("Search")
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(XCUIKeyboardKey.delete.rawValue.repeated(artist.count + 2) + albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        // Play keeps the album page; the mini player opens Now playing.
        openNowPlaying()
        sleep(4)
        let third = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "3, ")).firstMatch
        XCTAssertTrue(third.waitForExistence(timeout: 5))
        third.tap(); sleep(5)
        shot("bug-switched")
        XCTAssertEqual(app.buttons["np-play"].label, "Pause", "playing, but the play button says Play")

        // More like this: nothing from this album, and a ··· on each row.
        app.swipeUp(); sleep(2); shot("bug-similar")
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        XCTAssertGreaterThan(menus.count, 5, "More like this rows have no menu")
        let sameAlbum = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "· " + albumName))
        XCTAssertEqual(sameAlbum.count, 0, "More like this lists tracks from the playing album")
    }

    /// The last track of an album hands over to More like this; the playing recommendation is highlighted.
    /// Favourites (three segments), Recently played, Tracks, and Home's Recently added.
    func testCollectionPages() {
        signIn()
        func open(_ prefix: String) {
            let b = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch
            XCTAssertTrue(b.waitForExistence(timeout: 8), "no \(prefix)")
            b.tap(); sleep(3)
        }
        func back() { app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to'")).firstMatch.tap(); sleep(2) }
        tapButton("Playlists"); sleep(3)
        shot("c-tab")
        open("Favourites")
        XCTAssertTrue(app.staticTexts["Favourites"].firstMatch.exists)
        shot("c-fav-tracks")
        app.buttons["segment-Albums"].tap(); sleep(2); shot("c-fav-albums")
        app.buttons["segment-Artists"].tap(); sleep(2); shot("c-fav-artists")
        back()
        open("Recently played"); shot("c-recent")
        back()
        open("Tracks")
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label ENDSWITH ' tracks'")).firstMatch.waitForExistence(timeout: 20))
        shot("c-tracks")
        let field = app.textFields.firstMatch
        field.enter("a", in: app); sleep(1); shot("c-tracks-find")
        back()
        tapButton("Home"); sleep(2)
        let added = app.buttons["home-recently-added"]
        XCTAssertTrue(added.waitForExistence(timeout: 8)); added.tap(); sleep(3)
        XCTAssertTrue(app.staticTexts["Recently added"].firstMatch.exists)
        shot("c-added")
    }

    /// Play next confirms with a pill, and Undo takes the track back out.
    func testPlayNextUndo() throws {
        signIn()
        let albumName = try albumToPlay()
        tapButton("Search")
        let search = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(search.waitForExistence(timeout: 5))
        search.tap(); search.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap(); sleep(3)
        // The album's last track (not a Sonically similar row, whose menu has no Play next).
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        menus.element(boundBy: 2).tap()
        app.buttons["Play next"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Playing next"].waitForExistence(timeout: 3), "no Playing next pill")
        shot("pn-pill")
        app.buttons["Undo"].firstMatch.tap(); sleep(1)
        XCTAssertFalse(app.staticTexts["Playing next"].exists)
        openNowPlaying()
        // Undo left Up next as the album: track 2 still follows track 1.
        let upNext = app.buttons.matching(NSPredicate(format: "label BEGINSWITH '2, '")).firstMatch
        XCTAssertTrue(upNext.waitForExistence(timeout: 5))
        shot("pn-undone")
    }

    /// The album the queue was started from shows Pause; it pauses and resumes in place, and Play next
    /// doesn't change the context.
    func testPlayingContextPause() throws {
        signIn()
        let albumName = try albumToPlay()
        tapButton("Search")
        let search = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(search.waitForExistence(timeout: 5))
        search.tap(); search.typeText(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        shot("playing-context-idle")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        let pause = app.buttons["Pause \(albumName)"].firstMatch
        XCTAssertTrue(pause.waitForExistence(timeout: 10), "Play didn't become Pause")
        sleep(2); shot("playing-context-playing")
        pause.tap()
        let resume = app.buttons["Play \(albumName)"].firstMatch
        XCTAssertTrue(resume.waitForExistence(timeout: 5), "Pause didn't go back to Play")
        sleep(1); shot("playing-context-paused")
        resume.tap()
        XCTAssertTrue(pause.waitForExistence(timeout: 5), "Play didn't resume")
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        menus.element(boundBy: 2).tap()
        app.buttons["Play next"].firstMatch.tap(); sleep(1)
        XCTAssertTrue(pause.exists, "Play next changed the context")
    }

    /// A tapped More like this track plays now, highlighted in place, and Up next is left as it was.
    func testMoreLikeThisTapPlaysInPlace() throws {
        signIn()
        let albumName = try albumToPlay()
        for _ in 0..<3 where !app.textFields["Artists, albums, tracks"].exists { tapButton("Search"); sleep(2) }
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying(); sleep(3)
        let upNext = app.buttons.matching(NSPredicate(format: "label BEGINSWITH '2, '")).firstMatch
        XCTAssertTrue(upNext.waitForExistence(timeout: 5), "no Up next before")
        let rows = app.buttons.matching(identifier: "similar-row")
        for _ in 0..<3 where !(rows.element(boundBy: 1).exists && rows.element(boundBy: 1).isHittable) { app.swipeUp(); sleep(1) }
        let rec = rows.element(boundBy: Int(env["CORAL_TEST_REC_INDEX"] ?? "1") ?? 1)
        XCTAssertTrue(rec.waitForExistence(timeout: 10), "no More like this rows")
        let label = rec.label
        let probes = ["np-title", "np-play"].map { app.descendants(matching: .any)[$0].firstMatch }
        let upHead = app.staticTexts["Up next"].firstMatch, simHead = app.staticTexts["More like this"].firstMatch
        let y0 = (rec.frame.minY, upHead.frame.minY, simHead.frame.minY, probes.map(\.frame.height))
        shot("more-like-this-tap-before")
        rec.tap()
        sleep(2)
        let after = app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label BEGINSWITH %@", label)).firstMatch
        print("FLIGHT-PROBE before \(y0) after \((after.frame.minY, upHead.frame.minY, simHead.frame.minY, probes.map(\.frame.height)))")
        usleep(200_000); shot("more-like-this-tap-mid")
        sleep(3); shot("more-like-this-tap-after")
        let same = app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label == %@", label + ", Playing")).firstMatch
        XCTAssertTrue(same.exists && same.isSelected, "the tapped row isn't the one playing, in place")
        XCTAssertEqual(same.frame.minY, y0.0, accuracy: 0.5, "the tapped row moved")
        app.buttons["Back to the top"].firstMatch.tap(); sleep(2)
        XCTAssertTrue(upNext.waitForExistence(timeout: 5), "Up next changed")
        shot("more-like-this-tap-top")
    }

    /// Next on an unscrolled Now playing changes the track in place (recorded for the timing).
    func testNextChangesTrackInPlace() throws {
        signIn()
        let albumName = try albumToPlay()
        for _ in 0..<3 where !app.textFields["Artists, albums, tracks"].exists { tapButton("Search"); sleep(2) }
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying(); sleep(4)
        let title = app.staticTexts["np-title"].firstMatch
        let before = title.label
        shot("next-in-place-before")
        app.buttons["np-next"].tap()
        usleep(100_000); shot("next-in-place-100ms")
        sleep(3); shot("next-in-place-after")
        XCTAssertNotEqual(title.label, before, "the track didn't change")
        let playing = app.buttons.matching(NSPredicate(format: "label BEGINSWITH '2, ' OR label BEGINSWITH %@", title.label)).firstMatch
        XCTAssertTrue(playing.exists, "Up next lost its rows")
    }

    /// Go to album from a search track menu leaves search and opens the album.
    func testGoToAlbumFromSearch() throws {
        signIn()
        let albumName = try albumToPlay()
        let field = app.textFields["Artists, albums, tracks"]
        for _ in 0..<3 where !field.exists { tapButton("Search"); sleep(2) }
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app); sleep(3)
        let more = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '")).firstMatch
        XCTAssertTrue(more.waitForExistence(timeout: 10), "no track with a menu in the results")
        more.tap()
        let go = app.buttons["Go to album"].firstMatch
        XCTAssertTrue(go.waitForExistence(timeout: 3), "no Go to album")
        go.tap(); sleep(3)
        shot("go-to-album-from-search")
        XCTAssertFalse(field.exists && field.isHittable, "search stayed open")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10), "the album page didn't open")
    }

    /// Previous on the first autoplayed track goes back to the last queued one.
    func testPreviousFromAutoplayGoesToQueue() throws {
        signIn()
        let albumName = try albumToPlay()
        for _ in 0..<3 where !app.textFields["Artists, albums, tracks"].exists { tapButton("Search"); sleep(2) }
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        let info = app.staticTexts.matching(NSPredicate(format: "label CONTAINS ' tracks'")).firstMatch.label
        let count = Int(info.components(separatedBy: " tracks").first?.split(separator: " ").last ?? "") ?? 0
        XCTAssertGreaterThan(count, 0, "no track count in \(info)")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying(); sleep(3)
        let auto = app.buttons["Autoplay"].firstMatch
        for _ in 0..<4 where !auto.isHittable { app.swipeUp(); sleep(1) }
        if auto.value as? String != "On" { auto.tap(); sleep(1) }
        for _ in 0..<4 where !app.buttons["np-next"].isHittable { app.swipeDown(); sleep(1) }
        let title = app.staticTexts["np-title"].firstMatch
        for _ in 0..<(count - 1) { app.buttons["np-next"].tap(); sleep(2) }
        let last = title.label
        sleep(4) // let autoplay line up its track
        app.buttons["np-next"].tap(); sleep(1)
        let autoTitle = title.label
        XCTAssertNotEqual(autoTitle, last, "Next didn't move to the autoplayed track")
        app.buttons["Previous track"].firstMatch.tap(); sleep(3)
        shot("previous-from-autoplay")
        XCTAssertEqual(title.label, last, "Previous stayed on \(autoTitle)")
    }

    /// More like this shows 10, and Show more adds the next 10.
    func testMoreLikeThisShowMore() throws {
        signIn()
        let albumName = try albumToPlay()
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying(); sleep(4)
        let more = app.buttons["Show more tracks like this"].firstMatch
        for _ in 0..<6 where !(more.exists && more.isHittable) { app.swipeUp(); sleep(1) }
        let rows = app.buttons.matching(identifier: "similar-row").count
        if rows < 10 {
            // A small library: 10 or fewer recommendations, so there's nothing to show more of.
            XCTAssertFalse(more.exists, "Show more with only \(rows) recommendations")
            shot("more-like-this-few")
            throw XCTSkip("only \(rows) recommendations in this library")
        }
        XCTAssertTrue(more.waitForExistence(timeout: 5), "no Show more")
        XCTAssertEqual(app.buttons.matching(identifier: "similar-row").count, 10)
        shot("more-like-this-ten")
        more.tap(); sleep(1)
        // The next 10, or what's left; with nothing left the pill goes.
        let shown = app.buttons.matching(identifier: "similar-row").count
        XCTAssertGreaterThan(shown, 10)
        if shown < 20 { XCTAssertFalse(more.exists, "Show more with nothing left") }
        shot("more-like-this-twenty")
        app.swipeUp(); sleep(1); shot("more-like-this-pill")
    }

    /// The search field sits 8pt under the safe area.
    func testSearchFieldPosition() {
        signIn()
        let field = app.textFields["Artists, albums, tracks"]
        for _ in 0..<3 where !field.exists { tapButton("Search"); _ = field.waitForExistence(timeout: 3) }
        if !field.waitForExistence(timeout: 5) { shot("search-field-missing"); XCTFail("no search field") }
        sleep(1)
        print("SEARCH-FIELD-PROBE field \(field.frame) cancel \(app.buttons["Cancel"].firstMatch.frame) window \(app.windows.firstMatch.frame)")
        shot("search-field")
    }

    /// The genre most tracks share leads the album's details line.
    func testAlbumGenreFirst() throws {
        signIn()
        let albumName = try albumToPlay()
        let field = app.textFields["Artists, albums, tracks"]
        for _ in 0..<3 where !field.exists { tapButton("Search"); _ = field.waitForExistence(timeout: 3) }
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        let meta = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' tracks · '")).firstMatch
        XCTAssertTrue(meta.waitForExistence(timeout: 5), "no details line")
        print("GENRE-PROBE \(meta.label)")
        shot("album-genre")
    }

    /// Go to <album> in a More like this track's menu closes the player and opens the album.
    func testGoToAlbumFromPlayer() throws {
        signIn()
        let albumName = try albumToPlay()
        let field = app.textFields["Artists, albums, tracks"]
        for _ in 0..<3 where !field.exists { tapButton("Search"); _ = field.waitForExistence(timeout: 3) }
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        // Not on the album's own page.
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '")).element(boundBy: 0).tap()
        XCTAssertTrue(app.buttons["Play next"].firstMatch.waitForExistence(timeout: 3))
        XCTAssertFalse(app.buttons["Go to album"].exists, "Go to album on the album's own page")
        shot("go-to-album-own-menu")
        app.buttons["Play next"].firstMatch.tap(); sleep(1)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying(); sleep(3)
        let rows = app.buttons.matching(identifier: "similar-row")
        for _ in 0..<3 where !(rows.element(boundBy: 0).exists && rows.element(boundBy: 0).isHittable) { app.swipeUp(); sleep(1) }
        let title = rows.element(boundBy: 0).label.components(separatedBy: ", ").first ?? ""
        app.buttons["More options for \(title)"].firstMatch.tap()
        // Plain "Go to album" / "Go to artist" here.
        let go = app.buttons["Go to album"].firstMatch
        XCTAssertTrue(go.waitForExistence(timeout: 3), "no Go to album in the menu")
        XCTAssertTrue(app.buttons["Go to artist"].exists, "no Go to artist in the menu")
        shot("go-to-album-menu")
        go.tap(); sleep(3)
        XCTAssertFalse(app.buttons["np-play"].exists, "the player didn't close")
        let play = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch
        XCTAssertTrue(play.waitForExistence(timeout: 10), "the album page didn't open")
        shot("go-to-album-opened")
    }

    /// No Edit on the Playlists tab; swipe a playlist left for Delete (asks first). The queue scrolled
    /// shows the compact bar with an inline "Queue".
    func testPlaylistSwipeAndQueueBar() throws {
        signIn()
        let name = "UI swipe \(Int(Date().timeIntervalSince1970) % 100000)"
        tapButton("Playlists"); sleep(2)
        XCTAssertFalse(app.buttons["Edit playlists"].exists, "Edit mode is gone")
        app.buttons["New playlist"].firstMatch.tap()
        let field = app.textFields["Playlist name"].firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        shot("playlists-new-empty")
        field.typeText(name)
        app.buttons["Create"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Add music"].firstMatch.waitForExistence(timeout: 10))
        // Back to the tab's root.
        tapButton("Playlists"); sleep(2)
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name)).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 5))
        row.swipeLeft(); sleep(1)
        shot("playlists-swipe")
        // The red block is hidden from accessibility (VoiceOver gets a Delete action), so tap where it is.
        let y = row.frame.midY, w = app.frame.width
        app.coordinate(withNormalizedOffset: .zero).withOffset(CGVector(dx: w - 40, dy: y)).tap(); sleep(1)
        XCTAssertTrue(app.buttons["Delete playlist"].firstMatch.waitForExistence(timeout: 3), "Delete didn't ask first")
        app.buttons["Delete playlist"].firstMatch.tap(); sleep(3)
        XCTAssertFalse(row.exists, "the playlist is still listed")

        // The queue, scrolled.
        let albumName = try albumToPlay()
        tapButton("Search")
        let search = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(search.waitForExistence(timeout: 5))
        search.tap(); search.clearAndType(albumName)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap(); sleep(3)
        openNowPlaying()
        app.buttons["See all of the queue"].firstMatch.tap(); sleep(2)
        app.swipeUp(); app.swipeUp(); sleep(1)
        shot("queue-scrolled")
        XCTAssertTrue(app.staticTexts["Queue"].exists)
        XCTAssertTrue(app.buttons["Back to now playing"].isHittable)
        app.buttons["Back to now playing"].tap()
    }

    /// After Download from a track's ···, the menu offers Remove download,
    /// also after leaving and re-entering the album; Remove download brings Download back.
    func testRemoveDownload() throws {
        signIn()
        let albumName = try albumToPlay()
        func openAlbum() {
            tapButton("Search")
            let search = app.textFields["Artists, albums, tracks"]
            XCTAssertTrue(search.waitForExistence(timeout: 5))
            search.tap(); search.clearAndType(albumName)
            let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
            XCTAssertTrue(album.waitForExistence(timeout: 10))
            album.tap(); sleep(3)
        }
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        openAlbum()
        menus.element(boundBy: 1).tap()
        if app.buttons["Remove download"].exists { app.buttons["Remove download"].tap(); sleep(1); menus.element(boundBy: 1).tap() }
        app.buttons["Download"].firstMatch.tap()
        // New downloads = Ask: the quality sheet.
        if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
        sleep(15)
        menus.element(boundBy: 1).tap()
        shot("rd-menu-after")
        XCTAssertTrue(app.buttons["Remove download"].waitForExistence(timeout: 3), "no Remove download on the same page")
        app.buttons["Remove download"].tap(); sleep(1)
        menus.element(boundBy: 1).tap()
        XCTAssertTrue(app.buttons["Download"].waitForExistence(timeout: 3), "Download didn't come back")
        app.buttons["Download"].firstMatch.tap()
        if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
        sleep(15)
        // Come back to it fresh: relaunch (the download is on disk and in the index).
        app.terminate(); app.launchArguments = []; app.launch()
        XCTAssertTrue(app.staticTexts["Recently added"].waitForExistence(timeout: 20), "library did not load after relaunch")
        openAlbum()
        menus.element(boundBy: 1).tap()
        XCTAssertTrue(app.buttons["Remove download"].waitForExistence(timeout: 3), "no Remove download after re-entering")
        app.buttons["Remove download"].tap()
    }

    /// Offline (forced with -uitest-offline) lists the whole collection and greys what has no files on
    /// the phone. One track of the test album is downloaded, then: the tabs, search (the Offline pill under the
    /// filters), and the album page (every track, "1 of N tracks downloaded").
    func testOfflineLibrary() throws {
        signIn()
        let albumName = try albumToPlay()
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        func openAlbum(shotFirst: String? = nil) {
            let field = app.textFields["Artists, albums, tracks"]
            for _ in 0..<3 where !field.exists { tapButton("Search"); sleep(2) }
            XCTAssertTrue(field.waitForExistence(timeout: 5))
            field.enter(albumName, in: app)
            let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
            XCTAssertTrue(album.waitForExistence(timeout: 10))
            if let shotFirst { shot(shotFirst) }
            album.tap(); sleep(3)
        }
        openAlbum()
        XCTAssertTrue(menus.element(boundBy: 1).waitForExistence(timeout: 10))
        menus.element(boundBy: 1).tap()
        if app.buttons["Download"].waitForExistence(timeout: 3) {
            app.buttons["Download"].firstMatch.tap()
            if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
            sleep(20)
        } else {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()  // already downloaded: close the menu
        }

        app.terminate()
        app.launchArguments = ["-uitest-offline"]
        app.launch()
        let greyed = app.descendants(matching: .any).matching(NSPredicate(format: "value == 'Not downloaded'"))
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "no Offline pill")
        shot("offline-home")
        tapButton("Albums"); sleep(2)
        shot("offline-albums")
        XCTAssertGreaterThan(greyed.count, 0, "nothing greyed on the Albums tab")
        tapButton("Artists"); sleep(2)
        shot("offline-artists")
        tapButton("Playlists"); sleep(2)
        shot("offline-playlists")
        // Downloaded only is on by default offline: New playlist, then only downloaded playlists, no library rows.
        XCTAssertFalse(app.staticTexts["Your playlists"].exists, "offline Playlists shows the library rows with Downloaded only on")
        XCTAssertTrue(app.buttons["New playlist"].firstMatch.exists, "New playlist is gone offline")

        openAlbum(shotFirst: "offline-search")
        shot("offline-album")
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label CONTAINS 'downloaded'")).firstMatch.exists, "no '… of N tracks downloaded' line")
        XCTAssertGreaterThan(menus.count, 1, "offline album hides tracks that aren't downloaded")
        XCTAssertGreaterThan(greyed.count, 0, "no greyed tracks on the album page")
        XCTAssertFalse(app.staticTexts["Sonically similar"].exists, "Sonically similar shows offline")

        // A greyed track says why it doesn't play; so does Download offline.
        greyed.firstMatch.tap()
        let notDownloaded = app.staticTexts.matching(NSPredicate(format: "label ENDSWITH 'n’t downloaded'")).firstMatch
        XCTAssertTrue(notDownloaded.waitForExistence(timeout: 5), "no banner for a greyed track")
        shot("offline-banner-track")
        _ = notDownloaded.waitForNonExistence(timeout: 6)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Download'")).firstMatch.tap()
        XCTAssertTrue(app.staticTexts["You’re offline"].waitForExistence(timeout: 5), "no banner for Download offline")
        shot("offline-banner-download")
    }

    /// "Downloaded only" on Albums, Artists, Playlists and Search. Waits for each state; no sleeps.
    func testDownloadedOnlyFilter() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        // One track on the phone, so every filter has something to keep.
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        XCTAssertTrue(menus.element(boundBy: 1).waitForExistence(timeout: 10))
        menus.element(boundBy: 1).tap()
        if app.buttons["Download"].waitForExistence(timeout: 3) {
            app.buttons["Download"].firstMatch.tap()
            if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
            // Done when the track's menu offers Remove download.
            var done = false
            for _ in 0..<10 where !done {
                XCTAssertTrue(menus.element(boundBy: 1).waitForExistence(timeout: 5))
                menus.element(boundBy: 1).tap()
                done = app.buttons["Remove download"].waitForExistence(timeout: 3)
                app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
                if !done { _ = app.buttons["Remove download"].waitForExistence(timeout: 3) }
            }
            XCTAssertTrue(done, "the track didn't finish downloading")
        } else {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
        }

        // Relaunch signed in (setUp's -uitest-reset would sign out), so the library tabs read the new download.
        app.terminate(); app.launchArguments = []; app.launch()
        XCTAssertTrue(app.buttons["Albums"].firstMatch.waitForExistence(timeout: 20), "no tab bar after relaunch")
        func sortButton(_ tab: String) -> XCUIElement { app.buttons["sort-" + tab.lowercased()].firstMatch }
        func filterOn(_ tab: String, shotName: String) {
            tapButton(tab)
            let sort = sortButton(tab)
            XCTAssertTrue(sort.waitForExistence(timeout: 10), "\(tab) didn't open")
            XCTAssertFalse(sort.label.hasSuffix("Showing downloaded only"), "\(tab) starts filtered")
            sort.tap()
            XCTAssertTrue(app.buttons["Downloaded only"].waitForExistence(timeout: 5), "no Downloaded only in \(tab)'s menu")
            shot(shotName + "-menu")
            app.buttons["Downloaded only"].tap()
            let on = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label ENDSWITH 'Showing downloaded only'"), object: sort)
            XCTAssertEqual(XCTWaiter().wait(for: [on], timeout: 5), .completed, "\(tab)'s sort button doesn't say it's filtered")
            shot(shotName)
        }
        filterOn("Albums", shotName: "downloaded-only-albums")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + ",")).firstMatch.waitForExistence(timeout: 5), "the downloaded album isn't kept")
        filterOn("Artists", shotName: "downloaded-only-artists")
        filterOn("Playlists", shotName: "downloaded-only-playlists")
        XCTAssertFalse(app.staticTexts["Your playlists"].exists, "Downloaded only still shows the library rows")
        XCTAssertTrue(app.buttons["New playlist"].firstMatch.exists, "New playlist is gone")

        _ = searchAlbum(albumName)
        let toggle = app.buttons["Downloaded only"].firstMatch
        XCTAssertTrue(toggle.waitForExistence(timeout: 10), "no Downloaded only toggle in search")
        toggle.tap()
        XCTAssertTrue(toggle.isSelected, "the search toggle doesn't read as on")
        shot("downloaded-only-search")

        // Every test's launch (-uitest-reset) clears the filters, so nothing to undo here.
    }

    /// Make a playlist, add a track from an album's track menu, open it, remove the track, delete it.
    func testPlaylistFlow() throws {
        signIn()
        let albumName = try albumToPlay()
        let name = "UI test \(Int(Date().timeIntervalSince1970) % 100000)"
        let newPlaylist = app.buttons["New playlist"].firstMatch
        tapButton("Playlists")
        XCTAssertTrue(newPlaylist.waitForExistence(timeout: 10), "Playlists didn't open")
        shot("pl-tab")
        newPlaylist.tap()
        let field = app.textFields["Playlist name"].firstMatch
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(name, in: app)
        shot("pl-new")
        tapWhenReady(app.buttons["Create"].firstMatch, "Create in New playlist")
        XCTAssertTrue(app.buttons["Add music"].firstMatch.waitForExistence(timeout: 10), "the new playlist didn't open")
        shot("pl-empty")

        // Add a track from an album's track menu.
        openAlbum(albumName)
        let more = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '")).firstMatch
        XCTAssertTrue(more.waitForExistence(timeout: 10), "no track menus on \(albumName)'s page")
        let trackTitle = String(more.label.dropFirst("More options for ".count))
        more.tap()
        tapWhenReady(app.buttons["Add to playlist"].firstMatch, "Add to playlist in the track menu")
        let target = app.buttons["Add to \(name)"].firstMatch
        XCTAssertTrue(target.waitForExistence(timeout: 10), "the new playlist isn't in Add to playlist")
        shot("pl-addto")
        target.tap()
        XCTAssertTrue(target.waitForNonExistence(timeout: 10), "Add to playlist stayed open")

        // It's in the playlist: back to the Playlists tab's root (the new playlist's page is still on its stack).
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name + ", ")).firstMatch
        let deadline = Date().addingTimeInterval(20)
        while !row.exists, Date() < deadline {
            tapButton("Playlists")
            _ = row.waitForExistence(timeout: 3)
        }
        XCTAssertTrue(row.exists, "the new playlist isn't listed")
        let oneTrack = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label CONTAINS '1 track'"), object: row)
        XCTAssertEqual(XCTWaiter().wait(for: [oneTrack], timeout: 10), .completed, "the playlist row says \(row.label)")
        row.tap()
        let entry = app.buttons["More options for \(trackTitle)"].firstMatch
        XCTAssertTrue(entry.waitForExistence(timeout: 10), "the track isn't on the playlist page")
        shot("pl-page")
        entry.tap()
        tapLastMenuItem(app.buttons["Remove from playlist"].firstMatch, "Remove from playlist in the track menu")
        XCTAssertTrue(entry.waitForNonExistence(timeout: 10), "removing the only track didn't empty the playlist")
        XCTAssertTrue(app.buttons["Add music"].firstMatch.waitForExistence(timeout: 10), "no Add music on the empty playlist")
        shot("pl-removed")

        // Add music: search in the sheet, +, Done.
        app.buttons["Add music"].firstMatch.tap()
        let find = app.textFields.firstMatch
        XCTAssertTrue(find.waitForExistence(timeout: 5))
        find.enter(albumName, in: app)
        // Add music's rows: "Add <title>", then "<title>, added". The page behind has its own "Add music".
        let plus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Add ' AND label != 'Add music'")).firstMatch
        XCTAssertTrue(plus.waitForExistence(timeout: 20), "no results in Add music")
        let added = String(plus.label.dropFirst("Add ".count))
        plus.tap()
        XCTAssertTrue(app.buttons["\(added), added"].firstMatch.waitForExistence(timeout: 5), "the + didn't turn into a tick")
        shot("pl-addmusic")
        tapWhenReady(app.buttons["Done"].firstMatch, "Done in Add music")
        XCTAssertTrue(app.buttons["More options for \(added)"].firstMatch.waitForExistence(timeout: 10), "Add music didn't add the track")
        shot("pl-added")

        // Delete it: the page's menu, then the sheet's Delete playlist.
        tapWhenReady(app.buttons["More options"].firstMatch, "the playlist page's menu")
        tapWhenReady(app.buttons["Delete playlist"].firstMatch, "Delete playlist in the menu")
        let confirm = app.buttons["sheet-action"]
        XCTAssertTrue(confirm.waitForExistence(timeout: 5), "no delete sheet")
        shot("pl-delete-sheet")
        confirm.tap()
        XCTAssertTrue(app.buttons["Add music"].firstMatch.waitForNonExistence(timeout: 10), "the deleted playlist's page stayed open")
        XCTAssertTrue(row.waitForNonExistence(timeout: 10), "the playlist is still listed")
        shot("pl-deleted")
    }

    /// A favourite set on Now playing shows in the album page's track menu at once.
    func testFavouriteIsShared() throws {
        signIn()
        let albumName = try albumToPlay()
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch.label
        let heart = app.buttons.matching(NSPredicate(format: "label == 'Add to favourites' OR label == 'Remove from favourites'")).firstMatch
        XCTAssertTrue(heart.waitForExistence(timeout: 5))
        let wasOn = heart.label == "Remove from favourites"
        heart.tap(); sleep(2)
        app.buttons["Close player"].firstMatch.tap(); sleep(2)
        app.buttons["More options for \(title)"].firstMatch.tap(); sleep(1)
        shot("fav-menu")
        let expected = wasOn ? "Add to favourites" : "Remove from favourites"
        XCTAssertTrue(app.buttons[expected].firstMatch.waitForExistence(timeout: 3), "the album's track menu didn't pick up the change")
        // Play next and the other track menu items are there.
        XCTAssertTrue(app.buttons["Play next"].firstMatch.exists, "no Play next in the track menu")
        // Put it back.
        app.buttons[expected].firstMatch.tap(); sleep(2)
    }

    /// Shuffle plays every track once in one random order, then autoplay carries on.
    func testShuffleThenAutoplay() throws {
        signIn()
        let albumName = try albumToPlay()
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        app.buttons["Shuffle \(albumName)"].firstMatch.tap()
        openNowPlaying()
        sleep(3)
        var heard: [String] = []
        for step in 0..<5 {
            let title = app.staticTexts["np-title"].firstMatch
            XCTAssertTrue(title.waitForExistence(timeout: 5))
            heard.append(title.label)
            shot("sh-\(step)")
            app.buttons["np-next"].tap(); sleep(4)
        }
        print("SHUFFLE-ORDER \(heard)")
        XCTAssertEqual(Set(heard).count, 5, "shuffle repeated a track: \(heard)")
        app.swipeUp(); sleep(1); shot("sh-after")
        let rec = app.buttons.matching(NSPredicate(format: "selected == true AND NOT (label MATCHES %@)", "^[0-9]+, .*")).firstMatch
        XCTAssertTrue(rec.waitForExistence(timeout: 5), "autoplay didn't continue after the shuffled queue")
    }

    func testAutoplay() throws {
        signIn()
        let albumName = try albumToPlay()
        // The album's last track; CORAL_TEST_REC names the first recommendation, else any highlighted row counts.
        guard let last = try env["CORAL_TEST_LAST"] ?? TestLibrary.album(env).tracks.last?.title else { throw XCTSkip("\(albumName) has no tracks.") }
        let firstRec = env["CORAL_TEST_REC"]
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap(); sleep(3)
        let row = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", last)).firstMatch
        // A long album's last row is below the fold and the list only builds rows on screen: scroll down to it.
        var albumSwipes = 0
        while !(row.waitForExistence(timeout: 2) && row.isHittable) && albumSwipes < 10 { app.swipeUp(); albumSwipes += 1 }
        XCTAssertTrue(row.exists && row.isHittable, "no row for \(last) on the \(albumName) page")
        row.tap()
        openNowPlaying()
        // The switch sits beside More like this, under Up next.
        let autoplay = app.buttons["Autoplay"].firstMatch
        var swipes = 0
        while !autoplay.waitForExistence(timeout: 2) && swipes < 6 { app.swipeUp(); swipes += 1 }
        XCTAssertTrue(autoplay.exists, "no Autoplay switch")
        sleep(4); shot("ap-last")
        for _ in 0..<swipes { app.swipeDown() }
        XCTAssertTrue(app.buttons["np-next"].waitForExistence(timeout: 5))
        app.buttons["np-next"].tap(); sleep(5)
        app.swipeUp(); sleep(1)
        // The first recommendation plays and is highlighted in More like this.
        let rec = firstRec.map { app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", $0)).firstMatch }
            ?? app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label ENDSWITH ', Playing'")).firstMatch
        if !rec.waitForExistence(timeout: 5) { print("TREE-START"); print(app.debugDescription); print("TREE-END") }
        shot("ap-playing")
        XCTAssertTrue(rec.isSelected, "the first recommendation isn't the one playing")
    }

    /// Download an album from its page (asking for the quality), then see it in Settings → Downloads.
    func testDownloadAlbum() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        let circle = app.buttons["Download \(albumName)"].firstMatch
        XCTAssertTrue(circle.waitForExistence(timeout: 10), "no download circle on the album page")
        shot("dl-album")
        circle.tap()
        let confirm = app.buttons["download-confirm"]
        XCTAssertTrue(confirm.waitForExistence(timeout: 10), "no quality sheet after the download circle")
        shot("dl-sheet")
        confirm.tap()
        // Downloading: the circle's label changes from "Download …" once the sheet is gone.
        XCTAssertTrue(confirm.waitForNonExistence(timeout: 10), "the quality sheet stayed open")
        shot("dl-downloading")
        let done = app.buttons["Downloaded. Remove \(albumName) from this iPhone"]
        if !done.waitForExistence(timeout: 120) { shot("dl-not-done"); print(app.debugDescription) }
        XCTAssertTrue(done.exists, "album did not finish downloading")
        shot("dl-done")
        // Settings → Downloads lists it.
        // The album page's bar: "Back to <previous page>".
        tapBack()
        tapWhenReady(app.buttons["Account"].firstMatch, "Account button on the hub")
        tapWhenReady(app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Downloads")).firstMatch, "Downloads in Settings")
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS %@", albumName)).firstMatch.waitForExistence(timeout: 10),
                      "\(albumName) isn't in Settings → Downloads")
        shot("dl-page")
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
        let albumName = try albumToPlay(), artist = try albumArtist()
        signIn()
        shot("01-home")

        // Swipe through the hub sections.
        let pages = app.scrollViews.firstMatch
        pages.swipeLeft(); sleep(1); shot("02-artists")
        pages.swipeLeft(); sleep(2); shot("03-albums")
        pages.swipeLeft(); sleep(1); shot("04-playlists")
        tapButton("Home"); sleep(1)

        // Pull down to search.
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        start.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)))
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5), "pull to search did not open search")
        field.typeText(albumName)
        // A lone match shows as the Top result card.
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", "\(albumName) by \(artist)", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(1); shot("05-search")
        album.tap()

        // Album sleeve.
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(2); shot("06-album")
        app.swipeUp(); sleep(1); shot("07-album-scrolled")
        app.swipeDown(); sleep(1)

        // Play, then open Now playing from the mini player: time advances.
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        openNowPlaying()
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
        app.buttons["np-more"].tap(); sleep(1)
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
        app.buttons[artist].firstMatch.tap(); sleep(3)
        shot("13-artist")
        tapBack(); sleep(1)
        tapBack(); sleep(2)
        shot("14-home-after-play")

        // Account sheet.
        app.buttons["Account"].firstMatch.tap(); sleep(1)
        shot("15-account")
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons["Dark"].firstMatch.tap(); sleep(1)
        shot("16-account-dark")
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        shot("17-home-dark")

        // Lock the device: the lock screen should show Coral's now playing controls.
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        sleep(3)
        XCUIDevice.shared.press(.home)
        sleep(2)
        shot("18-lock-screen")
        unlock()
    }

    /// Hiding a track from recommendations (task 119): hide a track from a track menu, the notice and Undo, the Settings row and list, Recommend
    /// again, the empty list, and offline (greyed, the banner, nothing changes). Needs a debug session
    /// (CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN); CORAL_TEST_ALBUM names an album with at least two tracks.
    func testHideFromRecommendations() throws {
        let albumName = try albumToPlay()
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        func openAlbum() {
            searchHit(albumName, prefix: albumName).tap()
            XCTAssertTrue(menus.firstMatch.waitForExistence(timeout: 10), "the album page didn't open")
        }
        func item(_ label: String) -> XCUIElement { app.buttons[label].firstMatch }
        func openSettings() {
            // Account is on Home's top level: Home, and Home again pops to it.
            if !app.buttons["Account"].firstMatch.exists { tapButton("Home"); sleep(1) }
            if !app.buttons["Account"].firstMatch.isHittable { tapButton("Home"); sleep(1) }
            tapButton("Account", timeout: 20)
            XCTAssertTrue(app.buttons["Done"].firstMatch.waitForExistence(timeout: 5))
        }
        let hide = "Don’t recommend this track", again = "Recommend this track again", row = "Hidden from recommendations"

        try debugLaunch(offline: false)
        openAlbum()
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(hide).waitForExistence(timeout: 5), "no Don't recommend in the track menu")
        shot("hidden-tracks-menu")
        item(hide).tap()
        XCTAssertTrue(app.staticTexts[row].waitForExistence(timeout: 5), "no Hidden from recommendations notice")
        shot("hidden-tracks-notice")
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).waitForExistence(timeout: 5), "the menu didn't flip to Recommend this track again")
        shot("hidden-tracks-menu-again")
        item(again).tap()
        XCTAssertTrue(app.staticTexts["Recommended again"].waitForExistence(timeout: 5), "no Recommended again notice")
        app.buttons["Undo"].firstMatch.tap(); sleep(1)
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).waitForExistence(timeout: 5), "Undo didn't hide it again")
        // Close the menu by tapping above it, on the album art.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.15)).tap(); sleep(1)
        menus.element(boundBy: 1).tap()
        item(hide).tap(); sleep(2)

        openSettings()
        let settingsRow = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", row)).firstMatch
        XCTAssertTrue(settingsRow.waitForExistence(timeout: 5), "no Hidden from recommendations row")
        XCTAssertTrue(settingsRow.label.contains("2"), "the row doesn't count 2: \(settingsRow.label)")
        shot("hidden-tracks-settings")
        settingsRow.tap()
        let pills = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Recommend ' AND label ENDSWITH ' again'"))
        XCTAssertTrue(pills.firstMatch.waitForExistence(timeout: 10), "the list didn't load")
        XCTAssertEqual(pills.count, 2)
        shot("hidden-tracks-list")

        // Offline: the list as loaded, pills greyed; a tap says why and nothing changes. The album is downloaded
        // first, as offline Search lists only downloaded music.
        try downloadAlbums([albumName])
        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "not offline")
        openAlbum()
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).waitForExistence(timeout: 5))
        shot("hidden-tracks-menu-offline")
        item(again).tap()
        XCTAssertTrue(app.staticTexts["You’re offline"].waitForExistence(timeout: 3), "no offline banner")
        shot("hidden-tracks-offline-notice")
        openSettings()
        XCTAssertTrue(settingsRow.waitForExistence(timeout: 5))
        shot("hidden-tracks-settings-offline")
        settingsRow.tap()
        XCTAssertTrue(app.staticTexts["You’re offline"].waitForExistence(timeout: 3), "no offline banner in Settings")
        shot("hidden-tracks-settings-offline-notice")

        // Back online: recommend both again; the list ends empty.
        try debugLaunch(offline: false)
        openSettings()
        XCTAssertTrue(settingsRow.waitForExistence(timeout: 5))
        settingsRow.tap()
        XCTAssertTrue(pills.firstMatch.waitForExistence(timeout: 10))
        shot("hidden-tracks-list-online")
        pills.firstMatch.tap()
        sleep(1); shot("hidden-tracks-recommended-again")
        XCTAssertTrue(app.staticTexts["Recommended again"].waitForExistence(timeout: 5), "no Recommended again notice in the list")
        let one = pills.count
        XCTAssertEqual(one, 1, "Recommend again didn't take the row away")
        pills.firstMatch.tap()
        let empty = app.staticTexts["To hide a track, open its menu and choose “Don’t recommend this track”."]
        XCTAssertTrue(empty.waitForExistence(timeout: 5), "no empty lede")
        shot("hidden-tracks-empty")
    }
}

extension CoralUITests {
    /// Lock screen / Control Center: Coral's Now Playing controls drive the player.
    func testLockScreenControls() throws {
        // Sign-in through the UI is covered by the other tests; start signed in.
        let picked = try TestLibrary.album(env)
        guard let first = picked.track(0), let second = picked.track(1) else { throw XCTSkip("\(picked.name) has fewer than two tracks.") }
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_SERVER"] ?? "http://localhost:5032"
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = env["CORAL_TEST_TOKEN"] ?? env["CORAL_TEST_DEBUG_TOKEN"] ?? ""
        app.launch()
        XCTAssertTrue(app.buttons["Search"].firstMatch.waitForExistence(timeout: 15))
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.typeText(picked.name)
        // A lone match shows as the Top result card.
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", "\(picked.name) by \(picked.artist)", "Top result: " + picked.name)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(3); album.tap()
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
        XCTAssertTrue(springboard.staticTexts.containing(NSPredicate(format: "label CONTAINS %@", first)).firstMatch.waitForExistence(timeout: 10)
                      || springboard.otherElements.containing(NSPredicate(format: "label CONTAINS %@", first)).firstMatch.exists, "lock screen shows no now playing")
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
        XCTAssertTrue(springboard.staticTexts[second].waitForExistence(timeout: 10), "lock screen next did not advance")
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
    /// Screenshots: Now playing for one album in one appearance (CORAL_TEST_ALBUM, CORAL_TEST_SCHEME, CORAL_TEST_TAG).
    func testShotsNowPlaying() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "g"
        if env["CORAL_TEST_NO_RESET"] == nil { signIn() } else { XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); sleep(3) }
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        shot("\(tag)-home")
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(3); album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        openNowPlaying()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        sleep(5); shot("\(tag)-np")
        if env["CORAL_TEST_PLAYON"] != nil {
            app.buttons["Play on"].firstMatch.tap(); sleep(1); shot("\(tag)-playon")
            app.closePlayOn()
        }
        (app.buttons.matching(identifier: "More options").allElementsBoundByIndex.last { $0.isHittable } ?? app.buttons["More options"].firstMatch).tap(); sleep(1); shot("\(tag)-menu")
        if env["CORAL_TEST_EQ"] != nil {
            app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Equalizer")).allElementsBoundByIndex.last { $0.isHittable }?.tap()
            sleep(2)
            // Existing installs keep stored curves: make sure this device's curve is on.
            let devSwitch = app.switches["Equalizer on for this device"].firstMatch
            if devSwitch.exists, (devSwitch.value as? String) == "0" { devSwitch.tap(); sleep(1) }
            let auto = app.switches["Automatic preamp"].firstMatch
            if auto.exists, (auto.value as? String) == "0" { auto.tap(); sleep(1) }
            shot("\(tag)-eq")
            // Hold the 125 Hz point at +6 dB for 8 s; the host takes simctl screenshots meanwhile.
            let b31 = app.descendants(matching: .any).matching(NSPredicate(format: "label == %@", "31 Hz")).firstMatch
            if b31.exists {
                let o = b31.frame.origin
                let origin = app.coordinate(withNormalizedOffset: .zero)
                let start = origin.withOffset(CGVector(dx: o.x + 86, dy: o.y + 96))
                let end = origin.withOffset(CGVector(dx: o.x + 86, dy: o.y + 59))
                start.press(forDuration: 0.5, thenDragTo: end, withVelocity: 40, thenHoldForDuration: 10)
            }
            sleep(1); shot("\(tag)-eq-after-drag")
            // Automatic preamp off.
            if auto.exists { auto.tap(); sleep(1); shot("\(tag)-eq-manual"); auto.tap(); sleep(1) }
            app.swipeUp(); sleep(1); shot("\(tag)-eq-scrolled")
            // Another device's page: back link reads "Equalizer".
            let other = app.buttons.matching(NSPredicate(format: "label CONTAINS ','")).allElementsBoundByIndex.last { $0.isHittable && $0.frame.minY > 300 }
            if let other { other.tap(); sleep(2); shot("\(tag)-eq-other"); app.navigationBars.buttons.firstMatch.tap(); sleep(1) }
            return
        }
        app.buttons["Close options"].firstMatch.tap(); sleep(1)
        app.swipeUp(); sleep(1); shot("\(tag)-scrolled")
        if env["CORAL_TEST_DRAGPROBE"] != nil {
            // Which part of the panel scrolls: a slow drag from the title area, then one from the Up next rows.
            let w = app.windows.firstMatch
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.55)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35)))
            sleep(2); shot("\(tag)-probe-title")
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.88)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)))
            sleep(2); shot("\(tag)-probe-rows")
        }
        if env["CORAL_TEST_QUEUE"] != nil {
            let row = { (t: String) in self.app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", t)).allElementsBoundByIndex.first { $0.isHittable } }
            // The full queue. Move the 3rd track above the 2nd, then remove it (neither is playing), then clear.
            // The library pick has three tracks, so all three shots come out.
            app.buttons["See all of the queue"].firstMatch.tap(); sleep(2); shot("\(tag)-queue")
            let picked = try TestLibrary.album(env)
            if let ta = picked.track(2), let tb = picked.track(1), let a = row(ta), let b = row(tb) {
                a.press(forDuration: 1.2, thenDragTo: b); sleep(2); shot("\(tag)-queue-moved")
            }
            if let t = picked.track(2), let r = row(t) { r.swipeLeft(); sleep(1); shot("\(tag)-queue-swipe")
                // The Remove block bleeds past the screen edge, so tap its visible part.
                app.windows.firstMatch.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0)).withOffset(CGVector(dx: 0, dy: r.frame.midY)).tap()
                sleep(2); shot("\(tag)-queue-removed") }
            app.buttons["Back to now playing"].firstMatch.tap(); sleep(2); shot("\(tag)-after-edit")
            // Slide an Up next song left to show Remove.
            if let t = picked.track(1), let r = row(t) {
                r.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.45, dy: 0.5)))
                sleep(1); shot("\(tag)-upnext-swipe")
            }
            app.buttons["See all of the queue"].firstMatch.tap(); sleep(2)
            app.buttons["Clear the queue"].firstMatch.tap(); sleep(2); shot("\(tag)-queue-cleared")
            app.buttons["Back to now playing"].firstMatch.tap(); sleep(2); shot("\(tag)-after-clear")
            return
        }
        for _ in 0..<6 { app.swipeUp(velocity: .fast) }
        sleep(2); shot("\(tag)-end")
        app.buttons["Back to the top"].tap(); sleep(2)
        app.buttons["np-play"].tap(); sleep(1); shot("\(tag)-paused")
        app.buttons["np-play"].tap(); sleep(1)
        app.buttons["Close player"].tap(); sleep(2); shot("\(tag)-mini")
    }

    /// Screenshots: Home scrolled (inline bar) with the mini player, in the current session.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in. CORAL_TEST_ALBUM picks what plays.
    func testShotsHomeScrolled() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "h"
        signInUnlessKept()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(3); album.tap()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.waitForExistence(timeout: 10))
        sleep(1)
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch.tap()
        openNowPlaying()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        sleep(4); shot("\(tag)-np")
        app.buttons["More options"].firstMatch.tap(); sleep(1); shot("\(tag)-menu")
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
    /// Screenshots: pull to search held mid-pull and armed, for host-side screenshots (simctl) during the holds.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in.
    func testShotsPullToSearch() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        signInUnlessKept()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(2)
        let w = app.windows.firstMatch
        let top = w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)), withVelocity: 300, thenHoldForDuration: 5)
        sleep(3)
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)), withVelocity: 300, thenHoldForDuration: 5)
        sleep(3)
        shot("pull-after-\(scheme)")
    }

    /// Screenshots: play a track whose file is missing (CORAL_TEST_MISSING_TRACK on CORAL_TEST_MISSING_ALBUM).
    /// Never from the library pick: a picked track has its file.
    func testShotsCantPlay() throws {
        guard let albumName = env["CORAL_TEST_MISSING_ALBUM"], let trackName = env["CORAL_TEST_MISSING_TRACK"] else {
            throw XCTSkip("Needs CORAL_TEST_MISSING_ALBUM and CORAL_TEST_MISSING_TRACK, a track whose file is missing.")
        }
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "cp"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(3); album.tap()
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
    /// Screenshots: album, artist and discography pages. Run with CORAL_TEST_NO_RESET=1 after a run that
    /// signed in. CORAL_TEST_ALBUM picks the album, CORAL_TEST_SCHEME the appearance, CORAL_TEST_TAG the shot prefix.
    func testShotsLibraryPages() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "lib"
        if app.textFields["server"].waitForExistence(timeout: 3) { signIn() }
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(albumName, in: app)
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
        sleep(3); shot("\(tag)-search")
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        sleep(3); album.tap()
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
        let artist = try albumArtist()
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

extension CoralUITests {
    /// Screenshots: the Artists and Albums tabs in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsLibraryTabs() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "tabs"
        signInUnlessKept()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        tapButton("Artists"); sleep(3); shot("\(tag)-artists")
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Sort:'")).firstMatch.tap(); sleep(1); shot("\(tag)-artists-sort")
        app.tap(); sleep(1)
        tapButton("Albums"); sleep(3)
        app.buttons["Grid"].firstMatch.tap(); sleep(2); shot("\(tag)-albums-grid")
        app.buttons["List"].firstMatch.tap(); sleep(2); shot("\(tag)-albums-list")
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Sort:'")).firstMatch.tap(); sleep(1); shot("\(tag)-albums-sort")
    }
}

extension CoralUITests {
    /// Screenshots: the Settings sheet in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsSettings() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "set"
        signInUnlessKept()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2); shot("\(tag)-settings0")
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(2); shot("\(tag)-appearance")
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); shot("\(tag)-settings")
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Playback")).firstMatch.tap(); sleep(1); shot("\(tag)-playback")
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Mobile data")).firstMatch.tap(); sleep(1); shot("\(tag)-mobile")
        app.navigationBars.buttons.firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1)
        let link = { (t: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", t)).firstMatch }
        // Sessions: open, slide another session left (never tap Sign out), then the sign-out-all dialog (Cancel).
        link("Sessions").tap(); sleep(3); shot("\(tag)-sessions")
        let others = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' ago'")).allElementsBoundByIndex.filter { $0.isHittable }
        if let r = others.first {
            r.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.45, dy: 0.5)))
            sleep(1); shot("\(tag)-sessions-swipe")
            r.coordinate(withNormalizedOffset: CGVector(dx: 0.2, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0.5)))
            sleep(1)
        }
        let all = app.buttons["Sign out all other sessions"].firstMatch
        if all.exists { all.tap(); sleep(1); shot("\(tag)-sessions-all")
            if app.buttons["Cancel"].exists { app.buttons["Cancel"].firstMatch.tap() } else { app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)).tap() }
            sleep(1) }
        if !link("Music folders").exists { app.navigationBars.buttons.firstMatch.tap(); sleep(1) }
        if !link("Music folders").exists { app.navigationBars.buttons.firstMatch.tap(); sleep(1) }
        // Admin: Music folders (no scan) and Sound analysis.
        if link("Music folders").exists {
            link("Music folders").tap(); sleep(3); shot("\(tag)-folders")
            app.navigationBars.buttons.firstMatch.tap(); sleep(1)
            link("Sound analysis").tap(); sleep(3); shot("\(tag)-analysis")
            app.navigationBars.buttons.firstMatch.tap(); sleep(1)
        }
        link("Equalizer").tap(); sleep(2); shot("\(tag)-settings-eq")
        app.navigationBars.buttons.firstMatch.tap(); sleep(1)
        // Downloads, and Remove all's dialog (Cancel).
        link("Downloads").tap(); sleep(2); shot("\(tag)-downloads")
        app.swipeUp(); sleep(1); shot("\(tag)-downloads-bottom")
        let removeAll = app.buttons["Remove all downloads"].firstMatch
        if removeAll.exists { removeAll.tap(); sleep(1); shot("\(tag)-downloads-removeall")
            if app.buttons["Cancel"].exists { app.buttons["Cancel"].firstMatch.tap() } else { app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap() }
            sleep(1) }
        app.swipeDown(); sleep(1)
        if !link("Equalizer").exists { app.navigationBars.buttons.firstMatch.tap(); sleep(1) }
        app.swipeUp(); sleep(1); shot("\(tag)-settings-bottom")
        app.swipeDown(); sleep(1)
        app.buttons.matching(NSPredicate(format: "label ENDSWITH 'Account' AND label != 'Account'")).firstMatch.tap(); sleep(1); shot("\(tag)-account")
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Change password")).firstMatch.tap(); sleep(1); shot("\(tag)-password")
    }
}

extension CoralUITests {
    /// Screenshots: Search recent, results and nothing found, in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsSearch() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "search"
        signInUnlessKept()
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); sleep(3)
        app.buttons["Account"].firstMatch.tap(); sleep(2)
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch.tap(); sleep(1)
        app.buttons[scheme].firstMatch.tap(); sleep(1)
        app.navigationBars.buttons.firstMatch.tap(); sleep(1); app.buttons["Done"].firstMatch.tap(); sleep(1)
        tapButton("Search")
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        sleep(2); shot("\(tag)-recent")
        // Results: the first word of the library's artist.
        let query = try albumArtist().split(separator: " ").first.map(String.init) ?? "a"
        field.enter(query, in: app); sleep(3); shot("\(tag)-results")
        app.swipeUp(); sleep(1); shot("\(tag)-results-scrolled")
        app.buttons["Clear search"].firstMatch.tap(); sleep(1)
        field.enter("zzqxv", in: app); sleep(3); shot("\(tag)-nothing")
    }
}

extension XCUIElement {
    /// Focuses the field, waits for the keyboard (keys typed before it's up are dropped: CI typed "e Album" for
    /// "CI Fixture Album"), replaces the text and checks it took, retyping up to twice.
    func enter(_ text: String, in app: XCUIApplication) {
        for _ in 0..<3 {
            tap()
            _ = app.keyboards.firstMatch.waitForExistence(timeout: 5)
            clearAndType(text)
            if value as? String == text { return }
        }
        XCTFail("the field reads \(value ?? "nothing") instead of \(text)")
    }

    /// Replaces the field's text (the search field keeps the last query).
    func clearAndType(_ text: String) {
        if let v = value as? String, !v.isEmpty, v != placeholderValue {
            typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: v.count))
        }
        typeText(text)
    }
}

extension CoralUITests {
    /// Screenshots: the screens with changed copy, in the session given by
    /// CORAL_TEST_DEBUG_TOKEN. Shots only; it fails only when a screen can't be reached.
    func testCopyScreens() throws {
        try debugLaunch(offline: false)
        let link = { (t: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", t)).firstMatch }
        let back = { self.app.navigationBars.buttons.firstMatch.tap() }
        XCTAssertTrue(app.staticTexts["New to you"].waitForExistence(timeout: 20)); shot("copy-home")
        tapButton("Account", timeout: 10)
        XCTAssertTrue(link("Playback").waitForExistence(timeout: 5)); link("Playback").tap()
        XCTAssertTrue(app.navigationBars["Playback"].waitForExistence(timeout: 5)); shot("copy-playback")
        XCTAssertTrue(link("Wi-Fi").waitForExistence(timeout: 5)); link("Wi-Fi").tap()
        XCTAssertTrue(app.navigationBars["Wi-Fi"].waitForExistence(timeout: 5)); shot("copy-quality")
        back(); XCTAssertTrue(app.navigationBars["Playback"].waitForExistence(timeout: 5))
        back(); XCTAssertTrue(link("Sessions").waitForExistence(timeout: 5)); link("Sessions").tap()
        XCTAssertTrue(app.navigationBars["Sessions"].waitForExistence(timeout: 5))
        _ = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' ago'")).firstMatch.waitForExistence(timeout: 5)
        let signOutAll = app.buttons["Sign out all other sessions"].firstMatch
        for _ in 0..<20 where !(signOutAll.exists && signOutAll.isHittable) { app.swipeUp() }
        shot("copy-sessions")
        back(); XCTAssertTrue(link("Equalizer").waitForExistence(timeout: 5)); link("Equalizer").tap()
        XCTAssertTrue(app.navigationBars["Equalizer"].waitForExistence(timeout: 5)); shot("copy-eq")
        back(); XCTAssertTrue(link("Downloads").waitForExistence(timeout: 5)); link("Downloads").tap()
        let removeAll = app.buttons["Remove all downloads"].firstMatch
        if removeAll.waitForExistence(timeout: 5) {
            if !removeAll.isHittable { app.swipeUp() }
            removeAll.tap()
            XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Frees '")).firstMatch.waitForExistence(timeout: 5))
            shot("copy-remove-all")
        }
        try debugLaunch(offline: true)
        let pill = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Offline'")).firstMatch
        XCTAssertTrue(pill.waitForExistence(timeout: 20)); pill.tap()
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Can’t reach'")).firstMatch.waitForExistence(timeout: 5))
        shot("copy-offline-info")
    }
}

extension CoralUITests {
    /// Each VoiceOver band element sits on its own dot, so a press at the 1 kHz
    /// element's centre moves 1 kHz and leaves 2 kHz alone. Needs a debug session.
    func testEqBandElementsOnTheirDots() throws {
        try debugLaunch(offline: false)
        tapButton("Account", timeout: 20)
        let link = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Equalizer'")).firstMatch
        XCTAssertTrue(link.waitForExistence(timeout: 5)); link.tap()
        XCTAssertTrue(app.navigationBars["Equalizer"].waitForExistence(timeout: 5))
        let on = app.switches["Equalizer on for this device"].firstMatch
        if on.waitForExistence(timeout: 5), on.value as? String != "1" { on.tap() }
        let k1 = app.descendants(matching: .any)["1 kHz"].firstMatch, k2 = app.descendants(matching: .any)["2 kHz"].firstMatch
        XCTAssertTrue(k1.waitForExistence(timeout: 5) && k2.exists)
        let before1 = k1.value as? String, before2 = k2.value as? String
        let start = k1.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        start.press(forDuration: 0.1, thenDragTo: start.withOffset(CGVector(dx: 0, dy: -30)))
        let moved = expectation(for: NSPredicate(format: "value != %@", before1 ?? ""), evaluatedWith: k1)
        wait(for: [moved], timeout: 3)
        XCTAssertEqual(k2.value as? String, before2, "a press on 1 kHz moved 2 kHz")
        app.buttons["Reset"].firstMatch.tap()
    }
}

extension CoralUITests {
    /// Screenshots: the download Live Activity in a fixed state (-uitest-live-demo, or
    /// CORAL_TEST_LIVE_WAITING for the waiting state), on the Home Screen's Dynamic Island and the Lock Screen.
    func testLiveActivityShots() throws {
        let waiting = env["CORAL_TEST_LIVE_WAITING"] == "1"
        let tag = waiting ? "live-waiting" : "live"
        app.terminate()
        app.launchArguments = [waiting ? "-uitest-live-waiting" : "-uitest-live-demo"]
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
        XCUIDevice.shared.press(.home)
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        XCTAssertTrue(springboard.wait(for: .runningForeground, timeout: 10))
        let compact = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral download'")).firstMatch
        XCTAssertTrue(compact.waitForExistence(timeout: 15), "no compact Island")
        wait(for: [expectation(for: NSPredicate(format: "hittable == true"), evaluatedWith: compact)], timeout: 10)
        shot("\(tag)-island")
        // Long-press the Island (top centre) to expand it.
        springboard.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.035)).press(forDuration: 1.2)
        _ = springboard.buttons["Stop downloads"].waitForExistence(timeout: 5)
        shot("\(tag)-island-expanded")
        XCUIDevice.shared.press(.home)
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        let card = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral is downloading' OR label BEGINSWITH 'Coral download of'")).firstMatch
        _ = card.waitForExistence(timeout: 10)
        for b in ["Allow", "Always Allow"] where springboard.buttons[b].exists { springboard.buttons[b].tap() }
        _ = card.waitForExistence(timeout: 5)
        shot("\(tag)-lock")
    }

    /// The width in pixels of the black Island across the screen's centre, on the row through its middle.
    private func islandWidth(_ image: UIImage) -> Int {
        guard let cg = image.cgImage, let data = cg.dataProvider?.data, let p = CFDataGetBytePtr(data) else { return .max }
        let y = Int(Double(cg.height) * 0.035), mid = cg.width / 2, bpp = cg.bitsPerPixel / 8
        func dark(_ x: Int) -> Bool {
            let o = y * cg.bytesPerRow + x * bpp
            return Int(p[o]) + Int(p[o + 1]) + Int(p[o + 2]) < 40
        }
        guard dark(mid) else { return 0 }
        var l = mid, r = mid
        while l > 0, dark(l - 1) { l -= 1 }
        while r < cg.width - 1, dark(r + 1) { r += 1 }
        return r - l + 1
    }

    /// Stop in the expanded Island must work while Coral is in the background, and end the activity.
    func testLiveActivityStopInBackground() throws {
        app.terminate()
        app.launchArguments = ["-uitest-live-demo"]
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
        XCUIDevice.shared.press(.home)
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        XCTAssertTrue(springboard.wait(for: .runningForeground, timeout: 10))
        let compact = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral download'")).firstMatch
        XCTAssertTrue(compact.waitForExistence(timeout: 15), "no compact Island")
        wait(for: [expectation(for: NSPredicate(format: "hittable == true"), evaluatedWith: compact)], timeout: 10)
        springboard.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.035)).press(forDuration: 1.2)
        let stop = springboard.buttons["Stop downloads"]
        XCTAssertTrue(stop.waitForExistence(timeout: 5), "no Stop in the expanded Island")
        stop.tap()
        // SpringBoard's accessibility tree keeps the ended activity's elements, so look at the pixels: the Island
        // with no activity is about 408 px wide at 3x; with the compact activity about 556.
        let tapped = Date(), deadline = tapped.addingTimeInterval(10)   // SpringBoard keeps the expanded view 6.5–8.3 s
        var width = Int.max
        while Date() < deadline {
            width = islandWidth(XCUIScreen.main.screenshot().image)
            if width < 480 { break }
            RunLoop.current.run(until: Date().addingTimeInterval(0.25))
        }
        print("Island collapsed after \(Date().timeIntervalSince(tapped)) s (width \(width))")
        shot("live-after-stop")
        XCTAssertLessThan(width, 480, "the Island still shows the activity 10 s after Stop")
        XCTAssertNotEqual(app.state, .runningForeground, "Stop opened Coral")
    }
}

extension XCUIApplication {
    /// Closes the Play on sheet: a swipe down on its title.
    func closePlayOn() {
        let title = staticTexts["play-on-title"]
        guard title.waitForExistence(timeout: 3) else { return }
        title.swipeDown()
        _ = title.waitForNonExistence(timeout: 3)
    }
}
