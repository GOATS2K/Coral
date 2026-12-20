import XCTest

/// Drives the real app against a running Coral server. Configure with environment variables:
/// CORAL_TEST_SERVER, CORAL_TEST_USER, CORAL_TEST_PASSWORD, CORAL_TEST_SHOTS (folder for screenshots).
/// Against a server with no password (scripts/test-server.sh): CORAL_TEST_SERVER and CORAL_TEST_DEBUG_TOKEN.
/// The album comes from the library unless CORAL_TEST_ALBUM names one (TestLibrary).
///
/// The base of every feature's UI tests (SignInUITests, LibraryUITests, PlaybackUITests, …). It has no tests itself.
/// The tests never sleep: they wait for the element or condition they need next (the helpers below).
class CoralUITestCase: XCTestCase {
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
        // The app shows how many covers are loading (UITestProbe), for settle().
        app.launchEnvironment["CORAL_UITEST"] = "1"
        app.launch()
    }

    /// Experiment (test speed-up): end each test by terminating the app ourselves, so it doesn't get killed
    /// from outside after the test, which XCTest may treat as a crash to wait for.
    override func tearDown() {
        app?.terminate()
        super.tearDown()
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

    /// Waits for the screen to be still, then takes the screenshot.
    func settledShot(_ name: String) {
        settle()
        shot(name)
    }

    // MARK: Waiting

    /// Waits until the element's label is something other than `old` (a track change on Now playing).
    @discardableResult
    func waitForLabel(of element: XCUIElement, toLeave old: String, timeout: TimeInterval = 10) -> Bool {
        waitUntil(timeout: timeout) { element.exists && element.label != old }
    }

    /// Waits until the element's value is something other than `old` (the playback position moves).
    @discardableResult
    func waitForValue(of element: XCUIElement, toLeave old: String, timeout: TimeInterval = 10) -> Bool {
        waitUntil(timeout: timeout) { element.exists && (element.value as? String ?? "") != old }
    }

    /// See XCUIApplication.settle.
    func settle(timeout: TimeInterval = 10) { app.settle(timeout: timeout) }

    /// See XCUIApplication.scrollTo.
    @discardableResult
    func scrollTo(_ element: XCUIElement, up: Bool = true, swipes: Int = 6) -> Bool {
        app.scrollTo(element, up: up, swipes: swipes)
    }

    // MARK: Signing in

    /// Signs in and waits for a usable hub (see waitForHub). With no CORAL_TEST_PASSWORD but a token (the test server
    /// signs in without a password, scripts/test-server.sh), it starts the app in the debug session instead.
    /// Typing a password waits on what the sign-in screen shows, not a clock:
    /// - "Signing in" (the button while the request runs): keep waiting. CI sign-ins take 20 s and more.
    /// - the wrong-password error: a dropped keystroke (a secure field reads back empty), so retype the password.
    /// - "Sign in" again with no hub: the tap was lost or the request failed (timeout, server busy), so tap again.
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
        XCTAssertTrue(server.appears(within: 10))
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
            _ = hub.appears(within: 0.5)
        }
        if !hub.exists { shot("signin-failed"); print(app.debugDescription) }
        let shown = signInError.exists ? signInError.label : lastError
        XCTAssertTrue(hub.exists, "hub did not appear after \(attempts) sign-in attempts" + (shown.map { "; the app says: \($0)" } ?? "; no error shown"))
        XCTAssertTrue(server.disappears(within: 5), "the sign-in screen stayed over the hub")
        waitForHub()
    }

    /// The screenshot runs: in the session of an earlier run with CORAL_TEST_NO_RESET=1, else signed in now.
    func signInForShots() {
        if env["CORAL_TEST_NO_RESET"] == nil { signIn() } else { XCTAssertTrue(app.buttons["Account"].firstMatch.appears(within: 20), "not signed in") }
        settle()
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
            _ = recent.appears(within: 0.5)
        }
        shot("library-failed"); print(app.debugDescription)
        let shown = loadError.exists ? loadError.label : lastError
        XCTFail(recent.exists ? (app.keyboards.firstMatch.exists ? "the keyboard stayed up over the hub" : "no tappable Search tab on the hub")
                : "library did not load (Try again tapped \(retries) times)" + (shown.map { "; Home says: \($0)" } ?? "; no error shown"))
    }

    /// Clears the password field and types the password, once the keyboard is up (keys sent before it are dropped).
    func typePassword(_ pw: String) {
        let f = app.secureTextFields["password"]
        f.tap()
        _ = app.keyboards.firstMatch.appears(within: 5)
        f.typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: pw.count * 2 + 4))
        f.typeText(pw)
    }

    /// A debug session (CORAL_DEBUG_TOKEN), online or forced offline, in CORAL_TEST_THEME.
    func debugLaunch(offline: Bool) throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
        app.terminate()
        app.launchArguments = (offline ? ["-uitest-offline"] : []) + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
    }

    // MARK: Search and pages

    /// The search field.
    var searchField: XCUIElement { app.textFields["Artists, albums, tracks"] }

    /// Opens the Search tab and returns its field. A tap that lands while the tab bar is still settling does
    /// nothing, so tap again until the field is there.
    @discardableResult
    func openSearch(timeout: TimeInterval = 30) -> XCUIElement {
        let field = searchField
        let deadline = Date().addingTimeInterval(timeout)
        while !field.exists, Date() < deadline {
            tapButton("Search", timeout: max(1, deadline.timeIntervalSinceNow))
            _ = field.appears(within: 3)
        }
        if !field.exists { shot("no-search-field"); print(app.debugDescription) }
        XCTAssertTrue(field.exists, "search didn't open")
        return field
    }

    /// An album's row in search: an album row or the Top result card.
    func albumHit(_ name: String) -> XCUIElement {
        app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", name + " by", "Top result: " + name)).firstMatch
    }

    /// Searches for an album and returns its row (an album row or the Top result card). Each query runs one
    /// request; if it fails (the app shows the error) or is slow, enter the query again, which runs it again.
    func searchAlbum(_ name: String, timeout: TimeInterval = 45) -> XCUIElement {
        let field = openSearch()
        let row = albumHit(name)
        let deadline = Date().addingTimeInterval(timeout)
        var tries = 0
        while !row.exists, Date() < deadline {
            tries += 1
            if tries > 1 { print("no \(name) in search after try \(tries - 1), searching again") }
            field.enter(name, in: app)
            _ = row.appears(within: min(15, max(1, deadline.timeIntervalSinceNow)))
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
        while !play.appears(within: 5), Date() < deadline {
            if row.exists, row.isHittable { print("album page didn't open, tapping \(name) again"); row.tap() }
        }
        if !play.exists { shot("no-album-page"); print(app.debugDescription) }
        XCTAssertTrue(play.exists, "\(name)'s page didn't open")
        // Play shows at once, from the library list; the download circle and the track menus work only once the
        // album's tracks have loaded ("1, <title>, 4:38"), and a tap while the page slides in is lost.
        let track = app.buttons.matching(NSPredicate(format: "label MATCHES %@", "^[0-9]+, .*")).firstMatch
        if !track.appears(within: 15) { shot("no-album-tracks"); print(app.debugDescription) }
        XCTAssertTrue(track.exists, "\(name)'s tracks didn't load")
        settle()
    }

    /// Searches for any result starting with `prefix` (or the Top result card for `text`) and returns it.
    func searchHit(_ text: String, prefix: String) -> XCUIElement {
        let field = searchField
        tapButton("Search", timeout: 20)
        XCTAssertTrue(field.appears(within: 5))
        field.enter(text, in: app)
        let hit = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", prefix, "Top result: " + text)).firstMatch
        XCTAssertTrue(hit.appears(within: 10), "no search result for \(text)")
        return hit
    }

    /// Searches for a track and opens its ··· menu.
    func openTrackMenu(_ title: String) {
        let field = searchField
        // Search may be open already (a second track): its tab button then sits under the keyboard, and "Search"
        // would only match the keyboard's Search key.
        if !(field.exists && field.isHittable) { tapButton("Search", timeout: 20) }
        XCTAssertTrue(field.appears(within: 5))
        field.enter(title, in: app)
        // A lone match shows as the Top result card, which has no ··· menu; the Tracks scope lists it as a row.
        tapButton("Tracks", timeout: 10)
        // Offline, search starts on Downloaded only.
        if app.buttons["Show everything"].appears(within: 2) { app.buttons["Show everything"].tap() }
        tapButton("More options for \(title)", timeout: 10)
    }

    /// The Play (or Pause) button of the album or artist page on screen.
    var pagePlay: XCUIElement { app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Play '")).firstMatch }

    /// The track rows' ··· menus on the page.
    var trackMenus: XCUIElementQuery { app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '")) }

    /// Play no longer opens Now playing; tap the mini player.
    func openNowPlaying() {
        let mini = app.buttons["Open now playing"].firstMatch
        XCTAssertTrue(mini.appears(within: 10), "no mini player after Play")
        mini.tap()
        XCTAssertTrue(app.buttons["np-play"].appears(within: 10))
        // A tap while Now playing still slides in is lost.
        settle()
    }

    /// Settings › Appearance › `scheme`, then back to the hub. Waits for each screen before the next tap.
    func setTheme(_ scheme: String) {
        tapWhenReady(app.buttons["Account"].firstMatch, timeout: 20, "Account button")
        let appearance = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch
        tapWhenReady(appearance, "Appearance in Settings")
        tapWhenReady(app.buttons[scheme].firstMatch, "\(scheme) in Appearance")
        settle()
        app.navigationBars.buttons.firstMatch.tap()
        let done = app.buttons["Done"].firstMatch
        XCTAssertTrue(appearance.appears(within: 5), "Settings didn't come back")
        tapWhenReady(done, "Done in Settings")
        XCTAssertTrue(done.disappears(within: 5), "Settings stayed open")
        settle()
    }

    // MARK: Taps

    /// Waits for an element, then taps it. Fails with the element's description if it never comes.
    func tapWhenReady(_ element: XCUIElement, timeout: TimeInterval = 10, _ what: String) {
        if !element.appears(within: timeout) { shot("missing"); print(app.debugDescription) }
        XCTAssertTrue(element.exists, "no \(what)")
        element.tap()
    }

    /// Taps the last item of a context menu. A menu taller than its space scrolls, and XCUITest still counts an item
    /// below the visible part as hittable: on the CI VM the track menu ended at y 612 with Remove from playlist at
    /// 611–679, and the tap closed the menu instead. Scrolling the menu to its end first brings the item into view.
    func tapLastMenuItem(_ element: XCUIElement, _ what: String) {
        if !element.appears(within: 10) { shot("missing"); print(app.debugDescription) }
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
            _ = matches.firstMatch.appears(within: 0.25)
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
            _ = back.firstMatch.appears(within: 0.25)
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
            _ = a.appears(within: 0.25)
        }
        return nil
    }

    // MARK: Downloads

    /// Taps a track's ··· until the menu offers Remove download (the file is on the phone), closing the menu between
    /// tries by tapping above it. Returns false if it doesn't within `tries` menus.
    func waitForTrackDownloaded(_ menu: XCUIElement, tries: Int = 10) -> Bool {
        let remove = app.buttons["Remove download"]
        for _ in 0..<tries {
            XCTAssertTrue(menu.appears(within: 5))
            menu.tap()
            let done = remove.appears(within: 3)
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
            if done { _ = remove.disappears(within: 3); return true }
            _ = remove.appears(within: 3)
        }
        return false
    }

    /// Online: downloads whole albums (Summer Sampler and Glass Hours on the scratch data), waiting for each.
    func downloadAlbums(_ albums: [String]) throws {
        try debugLaunch(offline: false)
        for album in albums {
            searchHit(album, prefix: album).tap()
            let more = app.buttons["More options"].firstMatch
            XCTAssertTrue(more.appears(within: 10))
            more.tap()
            let download = app.buttons["Download"].firstMatch
            if download.appears(within: 3) {
                download.tap()
                if app.buttons["download-confirm"].appears(within: 3) { app.buttons["download-confirm"].tap() }
                // Done when the album's menu offers Remove download.
                var done = false
                for _ in 0..<15 where !done {
                    XCTAssertTrue(more.appears(within: 5))
                    more.tap()
                    done = app.buttons["Remove download"].appears(within: 2)
                    app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
                    if !done { _ = app.buttons["Remove download"].appears(within: 2) }
                }
                XCTAssertTrue(done, "\(album) didn't finish downloading")
            } else {
                app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()  // already downloaded
            }
        }
    }

    // MARK: The device

    /// Locks the device and wakes it to the lock screen.
    func lockAndWake() {
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        // Locked: Coral leaves the foreground.
        _ = waitUntil(timeout: 5) { self.app.state != .runningForeground }
        XCUIDevice.shared.press(.home) // wakes to the lock screen
        _ = springboard.wait(for: .runningForeground, timeout: 5)
        settle(timeout: 5)
    }

    /// Back from the lock screen so later tests start on an unlocked device.
    func unlock() {
        XCUIDevice.shared.press(.home)
        let sb = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        sb.swipeUp(velocity: .fast)
        _ = sb.wait(for: .runningForeground, timeout: 5)
    }
}

/// Waits until `condition` is true, checking it every 0.1 s (and returning as soon as it holds), at most `timeout`.
/// XCTest's own predicate expectations check about once a second, which made each wait last a second or more.
@discardableResult
func waitUntil(timeout: TimeInterval = 10, _ condition: () -> Bool) -> Bool {
    let deadline = Date().addingTimeInterval(timeout)
    while true {
        if condition() { return true }
        if Date() >= deadline { return false }
        // The poll interval: the run loop keeps running meanwhile.
        RunLoop.current.run(until: Date().addingTimeInterval(0.1))
    }
}

extension XCUIApplication {
    /// Waits until no cover is loading (the app's UITestProbe) and nothing on screen moves: two snapshots of the
    /// element frames in a row are the same (scrolling, a sheet or a page sliding in). Logs and goes on, with what
    /// moved, if the screen still moves after `timeout`:
    /// the screenshots it is for are only looked at.
    func settle(timeout: TimeInterval = 10) {
        var last: [Placed]?, previous: [Placed] = [], loading = "?"
        let still = waitUntil(timeout: timeout) {
            let (now, covers) = self.placed()
            loading = covers ?? "no probe"
            if let covers, covers != "0" { last = nil; return false }
            defer { previous = last ?? []; last = now }
            return now == last
        }
        if !still {
            let moving = zip(previous, last ?? []).filter { $0 != $1 }.prefix(3).map { "\($0.1)" }
            print("settle: still moving after \(timeout) s (covers loading: \(loading)): \(moving)")
        }
    }

    /// An element and where it is, for settle().
    struct Placed: Equatable, CustomStringConvertible {
        let type: XCUIElement.ElementType, id: String, label: String, frame: CGRect
        var description: String { "\(type.rawValue) \(id) '\(label)' \(frame)" }
    }

    /// One snapshot: where everything is, and the probe's count of covers loading (nil without the probe).
    private func placed() -> ([Placed], String?) {
        guard let root = try? snapshot() else { return ([], nil) }
        var out: [Placed] = [], covers: String?
        func walk(_ e: XCUIElementSnapshot) {
            if e.identifier == "uitest-covers" { covers = e.value as? String; return }
            // Left out: text (the playback time changes every second) and the playing track's bars, which move all
            // the time while it plays.
            if e.elementType != .staticText, e.label != "Playing" {
                out.append(Placed(type: e.elementType, id: e.identifier, label: e.label, frame: e.frame))
            }
            e.children.forEach(walk)
        }
        walk(root)
        return (out, covers)
    }

    /// Swipes the screen (up by default) until the element can be tapped, at most `swipes` times.
    @discardableResult
    func scrollTo(_ element: XCUIElement, up: Bool = true, swipes: Int = 6) -> Bool {
        for _ in 0..<swipes {
            if element.exists, element.isHittable { return true }
            if up { swipeUp() } else { swipeDown() }
            settle(timeout: 3)
        }
        return element.exists && element.isHittable
    }
}

extension String { func repeated(_ n: Int) -> String { String(repeating: self, count: n) } }

extension XCUIElement {
    /// Waits until the element exists, checking every 0.1 s. XCTest's waitForExistence checks first after about a
    /// second, so it took a second even for an element that was already there.
    @discardableResult
    func appears(within timeout: TimeInterval) -> Bool { waitUntil(timeout: timeout) { exists } }

    /// Waits until the element is gone, checking every 0.1 s (see appears).
    @discardableResult
    func disappears(within timeout: TimeInterval) -> Bool { waitUntil(timeout: timeout) { !exists } }

    /// Focuses the field, waits for the keyboard (keys typed before it's up are dropped: CI typed "e Album" for
    /// "CI Fixture Album"), replaces the text and checks it took, retyping up to twice.
    func enter(_ text: String, in app: XCUIApplication) {
        for _ in 0..<3 {
            tap()
            _ = app.keyboards.firstMatch.appears(within: 5)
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
