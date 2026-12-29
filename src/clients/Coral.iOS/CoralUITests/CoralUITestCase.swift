import XCTest

/// Drives the real app against a running Coral server. Configure with environment variables:
/// CORAL_TEST_SERVER, CORAL_TEST_USER, CORAL_TEST_PASSWORD, CORAL_TEST_SHOTS (folder for screenshots).
/// Against a server with no password (scripts/test-server.sh): CORAL_TEST_SERVER and CORAL_TEST_DEBUG_TOKEN.
/// The album comes from the library unless CORAL_TEST_ALBUM names one (TestLibrary).
///
/// The base of every feature's UI tests (SignInUITests, LibraryUITests, PlaybackUITests, …). It has no tests itself.
/// How to write one: docs/ios-ui-tests.md. In short: the tests never sleep, they tap only what can be tapped
/// (tapWhenReady, tap(_:until:)), and they start signed in through a token unless sign-in is what they test.
@MainActor
class CoralUITestCase: XCTestCase {
    let env = ProcessInfo.processInfo.environment
    var app: XCUIApplication!
    var shots: URL?
    /// Whether the app started in a session from TestLibrary.sessionToken (see startsOnSignIn).
    private(set) var tokenSession = false

    /// True for a class that tests signing in: its tests start on the sign-in screen and signIn() types the password.
    /// Every other test starts signed in through a token, which skips about 10 s of typing and iOS's "Save Password?"
    /// sheet. That sheet runs outside the app, a test can't dismiss it, and while it's up nothing can be tapped (main's
    /// runs failed on it).
    class var startsOnSignIn: Bool { false }

    override func setUp() async throws {
        continueAfterFailure = false
        shots = env["CORAL_TEST_SHOTS"].map { URL(fileURLWithPath: $0) }
        app = XCUIApplication()
        // CORAL_TEST_NO_RESET keeps the signed-in session from the previous run (for screenshot runs).
        let reset = env["CORAL_TEST_NO_RESET"] == nil
        app.launchArguments = reset ? ["-uitest-reset"] : []
        if let ao = env["CORAL_TEST_MPV_AO"] { app.launchEnvironment["MPV_AO"] = ao }
        // The app shows how many covers are loading (UITestProbe), for settle().
        app.launchEnvironment["CORAL_UITEST"] = "1"
        // UIKit's animations off (UITestProbe): each step's wait for the app to go idle is shorter. CORAL_TEST_ANIMATIONS=1
        // keeps them, to watch a run or to test an animation.
        if env["CORAL_TEST_ANIMATIONS"] != "1" { app.launchEnvironment["CORAL_UITEST_ANIMATIONS"] = "off" }
        // A notice stays until closeNotice or the next one, so a test sees it however slow the Mac is. In the environment,
        // which a test's own launchArguments don't replace.
        app.launchEnvironment["CORAL_UITEST_NOTICES"] = "stay"
        if reset, !Self.startsOnSignIn, let server = env["CORAL_TEST_SERVER"], let token = TestLibrary.sessionToken(env) {
            app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
            app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
            tokenSession = true
        }
        prepareLaunch()
        app.launch()
    }

    /// Changes the launch before setUp launches the app (arguments, environment), for a class whose tests all start
    /// the same special way. Relaunching in the test instead costs about 6 s.
    func prepareLaunch() {}

    /// For prepareLaunch: starts in the tests' password session instead of the debug one, so the app shows the user's name
    /// and has a refresh token. Typing the password would bring up iOS's Save Password sheet. Without
    /// CORAL_TEST_PASSWORD, or with CORAL_TEST_NO_RESET, the launch stays as setUp made it.
    func startInPasswordSession() {
        guard env["CORAL_TEST_NO_RESET"] == nil, let server = env["CORAL_TEST_SERVER"],
              let session = TestLibrary.passwordSession(env) else { return }
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = nil
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = nil
        app.launchEnvironment["CORAL_UITEST_SESSION_SERVER"] = server
        app.launchEnvironment["CORAL_UITEST_SESSION_USER"] = session.user
        app.launchEnvironment["CORAL_UITEST_SESSION_TOKEN"] = session.access
        app.launchEnvironment["CORAL_UITEST_SESSION_REFRESH"] = session.refresh
        tokenSession = true
    }

    /// Experiment (test speed-up): end each test by terminating the app ourselves, so it doesn't get killed
    /// from outside after the test, which XCTest may treat as a crash to wait for.
    override func tearDown() async throws {
        app?.terminate()
        try await super.tearDown()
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

    /// Closes a notice with a tap. In UI tests a notice stays until then (CORAL_UITEST_NOTICES): close it before a step
    /// it could cover, and before checking for another notice with the same text.
    func closeNotice(_ notice: XCUIElement, _ what: String) {
        tapWhenReady(notice, what)
        XCTAssertTrue(notice.disappears(within: 10), "\(what) stayed after a tap")
    }

    /// See XCUIApplication.settle.
    func settle(timeout: TimeInterval = 10) { app.settle(timeout: timeout) }

    /// See XCUIApplication.scrollTo.
    @discardableResult
    func scrollTo(_ element: XCUIElement, up: Bool = true, swipes: Int = 6) -> Bool {
        app.scrollTo(element, up: up, swipes: swipes)
    }

    // MARK: Signing in

    /// Waits for a usable hub (see waitForHub) in the token session setUp started, or on the sign-in screen (a class
    /// with startsOnSignIn, or no token) signs in with the password first.
    /// Typing a password waits on what the sign-in screen shows, not a clock:
    /// - "Signing in" (the button while the request runs): keep waiting. CI sign-ins take 20 s and more.
    /// - the wrong-password error: a dropped keystroke (a secure field reads back empty), so retype the password.
    /// - "Sign in" again with no hub: the tap was lost or the request failed (timeout, server busy), so tap again.
    func signIn() {
        if tokenSession { waitForHub(); return }
        let server = app.textFields["server"]
        XCTAssertTrue(server.appears(within: 10))
        // enter() waits for the keyboard and checks the text took: a dropped key in the address is a "Can't reach".
        server.enter(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032", in: app)
        useUsernameAndPassword()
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

    /// On the sign-in screen, after the server's address: brings Username and Password back. Every test server lets the
    /// tests in without a password (they run on its own computer), so the card is always on its way.
    func useUsernameAndPassword() {
        tapWhenReady(app.buttons["Use a username and password"], timeout: 15, "Use a username and password")
        XCTAssertTrue(app.textFields["username"].appears(within: 5), "the fields didn't come back")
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
            // The sign-in keyboard can still be sliding away: a tab tapped during that animation is lost.
            if recent.exists, !app.keyboards.firstMatch.exists,
               search.allElementsBoundByIndex.contains(where: { $0.isHittable }) { return }
            if app.textFields["server"].exists { shot("signed-out"); XCTFail("signed out: the sign-in screen is showing"); return }
            dismissInterruptions()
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
        guard let server = env["CORAL_TEST_SERVER"], let token = TestLibrary.sessionToken(env) else { throw XCTSkip("needs a debug session") }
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
        tap(row, opens: play, timeout: 30, "\(name) in search")
        // Play shows at once, from the library list; the download circle and the track menus work only once the
        // album's tracks have loaded ("1, <title>, 4:38"), and a tap while the page slides in is lost.
        let track = app.buttons.matching(NSPredicate(format: "label MATCHES %@", "^[0-9]+, .*")).firstMatch
        // The page gives the server 4 s. On a busy Mac that can be too short: the page then shows Try again, which a user
        // would tap, so the test taps it too, once.
        let retry = app.buttons["Try again"].firstMatch
        if waitForEither(track, retry, timeout: 15) == retry {
            print("\(name)'s page couldn't load its tracks, Try again")
            tapButton("Try again")
        }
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
        // Offline, search starts on Downloaded only: wait for the row or Show everything, whichever comes (waiting a
        // fixed 2 s for Show everything cost every online test that much).
        let row = app.buttons["More options for \(title)"].firstMatch, everything = app.buttons["Show everything"]
        if waitForEither(row, everything, timeout: 10) == everything { tapWhenReady(everything, "Show everything in search") }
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

    /// What iOS can put over the app that a test can dismiss: the swipe typing tip, and after a password sign-in the
    /// Save Password prompt where it's in a tree the test can see (it often isn't, which is why tests start in a token
    /// session). A token session skips that look: it queries SpringBoard, which takes a while on CI.
    func dismissInterruptions() {
        if !tokenSession { dismissSavePassword() }
        dismissSwipeTypingTip()
    }

    /// Waits until the element can be tapped (it exists and is on screen, not covered), then taps it once. An element
    /// can exist long before that: still sliding in, off screen, or under a sheet, and XCUITest then taps nothing
    /// (hit point {-1, -1}: main's testDownloadAlbum failed so). For a tap that opens something, use tap(_:until:).
    func tapWhenReady(_ element: XCUIElement, timeout: TimeInterval = 10, _ what: String) {
        // Interruptions are looked for only when the element isn't ready: each look is a query (0.1–0.2 s).
        let ready = waitUntil(timeout: timeout) {
            if element.exists, element.isHittable { return true }
            dismissInterruptions()
            return false
        }
        if !ready { shot("missing"); print(app.debugDescription) }
        XCTAssertTrue(ready, element.exists ? "\(what) is there but can't be tapped" : "no \(what)")
        element.tap()
    }

    /// Taps Download on the quality sheet when it comes up (the app asks only for the first download). The sheet
    /// slides in: a tap before it stops lands off screen (hit point {-1, -1}) and is lost, so wait for it to settle.
    func confirmDownloadIfAsked() {
        let confirm = app.buttons["download-confirm"]
        guard confirm.appears(within: 3) else { return }
        settle()
        tapWhenReady(confirm, "Download in the quality sheet")
    }

    /// Taps the element, once it can be tapped, until `outcome` holds: for a tap that opens something (a sheet, a
    /// page, a menu). A tap that lands while the screen still moves does nothing, so it taps again after 3 s, but only
    /// while the outcome hasn't come and the element is still there to tap. Only where a second tap is harmless: not for
    /// toggles (Play, Like), which it would undo, nor for actions (Delete, Add, Download), which it would repeat when the
    /// first is just slow; use tapWhenReady for those. Returns whether the outcome came; fails the test if it didn't.
    @discardableResult
    func tap(_ element: XCUIElement, until outcome: () -> Bool, timeout: TimeInterval = 20, _ what: String) -> Bool {
        var taps = 0
        let done = waitUntil(timeout: timeout) {
            if outcome() { return true }
            guard element.exists, element.isHittable else { dismissInterruptions(); return false }
            if taps > 0 { print("\(what): nothing after tap \(taps), tapping again") }
            taps += 1
            element.tap()
            return waitUntil(timeout: 3, outcome)
        }
        if !done { shot("no-outcome"); print(app.debugDescription) }
        XCTAssertTrue(done, taps == 0 ? "\(what): never tappable" : "\(what): nothing after \(taps) taps")
        return done
    }

    /// tap(_:until:) for a tap that brings up `target`.
    @discardableResult
    func tap(_ element: XCUIElement, opens target: XCUIElement, timeout: TimeInterval = 20, _ what: String) -> Bool {
        tap(element, until: { target.exists }, timeout: timeout, what)
    }

    /// Taps the last item of a context menu. A menu taller than its space scrolls, and XCUITest still counts an item
    /// below the visible part as hittable: on the CI VM the track menu ended at y 612 with Remove from playlist at
    /// 611–679, and the tap closed the menu instead. So this scrolls until the whole item is in the menu's visible part.
    /// One swipe isn't always enough: a busy simulator can take it without scrolling (CI runs 51784462618, 51894128399).
    func tapLastMenuItem(_ element: XCUIElement, _ what: String) {
        if !element.appears(within: 10) { shot("missing"); print(app.debugDescription) }
        XCTAssertTrue(element.exists, "no \(what)")
        let holdsItem = NSPredicate(format: "label == %@", element.label)
        let menu = app.collectionViews.containing(holdsItem).firstMatch
        // The menu's own frame is as tall as the screen: its visible part is the smallest box around it.
        let boxes = app.otherElements.containing(holdsItem)
        let inView = waitUntil(timeout: 20) {
            let bottom = boxes.allElementsBoundByIndex.map(\.frame.maxY).min() ?? .infinity
            if !menu.exists || element.frame.maxY <= bottom + 1 { return true }
            menu.swipeUp()
            return false
        }
        XCTAssertTrue(inView, "\(what) didn't scroll into view")
        element.tap()
    }

    /// Taps the first button with this label that can be tapped. On a fresh simulator the first match is
    /// sometimes a copy that isn't on screen (hit point {-1,-1}), so `firstMatch.tap()` silently does nothing.
    /// `byLabel` matches the label: the system Back button's identifier is "chevron.left".
    func tapButton(_ label: String, timeout: TimeInterval = 10, byLabel: Bool = false) {
        let matches = byLabel ? app.buttons.matching(NSPredicate(format: "label == %@", label))
                              : app.buttons.matching(identifier: label)
        let tapped = waitUntil(timeout: timeout) {
            if let b = matches.allElementsBoundByIndex.first(where: { $0.exists && $0.isHittable }) { b.tap(); return true }
            dismissInterruptions()
            return false
        }
        if tapped { return }
        shot("no-tappable-" + label)
        print(app.debugDescription)
        XCTFail("no tappable \"\(label)\" button")
    }

    /// Opens a page of the Library tab by its tile: "Albums", "Artists" or "Tracks".
    func openLibrary(_ page: String, timeout: TimeInterval = 20) {
        let tile = app.buttons["library-" + page.lowercased()]
        tapButton("Library", timeout: timeout)
        // The tab opens on the page it was left on: a second tap goes to the overview.
        if !tile.appears(within: 3) { tapButton("Library") }
        tapWhenReady(tile, timeout: timeout, "\(page) in Library")
        XCTAssertTrue(app.buttons["Back to Library"].firstMatch.appears(within: 10), "\(page) didn't open")
    }

    /// Taps the page bar's back button ("Back to <previous page>") that is on screen.
    func tapBack(timeout: TimeInterval = 10) {
        let back = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to '"))
        let tapped = waitUntil(timeout: timeout) {
            guard let b = back.allElementsBoundByIndex.first(where: { $0.exists && $0.isHittable }) else { return false }
            b.tap()
            return true
        }
        if tapped { return }
        shot("no-tappable-back")
        // What covers it: the back buttons' frames, the app's tree, and SpringBoard's (a system alert or banner).
        for b in back.allElementsBoundByIndex { print("back button \(b.label): frame \(b.frame), hittable \(b.isHittable)") }
        print(app.debugDescription)
        print(XCUIApplication(bundleIdentifier: "com.apple.springboard").debugDescription)
        XCTFail("no tappable back button")
    }

    /// The keyboard's one-time swipe typing tip ("Speed up your typing…" with Continue) covers the keyboard, its
    /// Search key included. A fresh simulator shows it at some point after a few keyboards (CI, testTrackRadio).
    func dismissSwipeTypingTip() {
        let tip = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Speed up your typing'")).firstMatch
        if tip.exists, app.buttons["Continue"].exists { app.buttons["Continue"].tap() }
    }

    /// The labels of the buttons on screen, in order, from one snapshot. Reading `allElementsBoundByIndex` asks
    /// XCUITest once per button (29 queries, 1.5 s, for a track menu).
    func buttonLabels() -> [String] {
        guard let root = try? app.snapshot() else { return [] }
        var labels: [String] = []
        func walk(_ e: XCUIElementSnapshot) {
            if e.elementType == .button { labels.append(e.label) }
            e.children.forEach(walk)
        }
        walk(root)
        return labels
    }

    /// Waits until one of two elements exists; returns it, or nil on timeout.
    func waitForEither(_ a: XCUIElement, _ b: XCUIElement, timeout: TimeInterval) -> XCUIElement? {
        var found: XCUIElement?
        _ = waitUntil(timeout: timeout) {
            found = a.exists ? a : b.exists ? b : nil
            return found != nil
        }
        return found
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
            closeTrackMenu()
            if done { return true }
            _ = remove.appears(within: 3)
        }
        return false
    }

    /// Closes a track's menu by tapping above it, and checks that it's gone. On a busy simulator the tap can be lost, and
    /// the open menu then covers the page's back button (CI run 51568408602).
    func closeTrackMenu() {
        let item = app.buttons["Play next"].firstMatch
        let closed = waitUntil(timeout: 10) {
            if !item.exists { return true }
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
            return item.disappears(within: 3)
        }
        XCTAssertTrue(closed, "the track's menu didn't close")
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
                confirmDownloadIfAsked()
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
