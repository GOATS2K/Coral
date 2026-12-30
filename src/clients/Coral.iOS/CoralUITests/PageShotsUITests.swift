import XCTest

/// Screenshot runs of the library tabs, Search and the screens with changed copy. They save screens for review and fail
/// only when a screen can't be reached. They start signed in, or keep an earlier run's session with
/// CORAL_TEST_NO_RESET=1.
final class PageShotsUITests: CoralUITestCase {
    /// The screenshots show the signed-in user's name.
    override func prepareLaunch() { startInPasswordSession() }

    /// Screenshots: the Artists and Albums tabs, signed in (signInForShots).
    func testShotsLibraryTabs() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "tabs"
        signInForShots()
        setTheme(scheme)
        let sortItem = app.buttons["Downloaded only"].firstMatch
        openLibrary("Artists")
        XCTAssertTrue(app.buttons["sort-artists"].firstMatch.appears(within: 10), "Artists didn't open")
        settledShot("\(tag)-artists")
        app.buttons["sort-artists"].firstMatch.tap()
        XCTAssertTrue(sortItem.appears(within: 5), "the sort menu didn't open")
        settledShot("\(tag)-artists-sort")
        app.tap()
        XCTAssertTrue(sortItem.disappears(within: 5), "the sort menu stayed open")
        openLibrary("Albums")
        XCTAssertTrue(app.buttons["sort-albums"].firstMatch.appears(within: 10), "Albums didn't open")
        settle()
        app.buttons["Grid"].firstMatch.tap(); settledShot("\(tag)-albums-grid")
        app.buttons["List"].firstMatch.tap(); settledShot("\(tag)-albums-list")
        app.buttons["sort-albums"].firstMatch.tap()
        XCTAssertTrue(sortItem.appears(within: 5), "the sort menu didn't open")
        settledShot("\(tag)-albums-sort")
    }

    /// Screenshots: Search recent, results and nothing found,, signed in (signInForShots).
    func testShotsSearch() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "search"
        signInForShots()
        setTheme(scheme)
        let field = openSearch()
        settledShot("\(tag)-recent")
        // Results: the first word of the library's artist.
        let query = try albumArtist().split(separator: " ").first.map(String.init) ?? "a"
        field.enter(query, in: app)
        _ = app.buttons.matching(NSPredicate(format: "label CONTAINS[c] %@", query)).firstMatch.appears(within: 10)
        settledShot("\(tag)-results")
        app.swipeUp(); settledShot("\(tag)-results-scrolled")
        app.buttons["Clear search"].firstMatch.tap()
        _ = waitUntil(timeout: 5) { (field.value as? String ?? "") != query }
        field.enter("zzqxv", in: app)
        _ = app.staticTexts["No results for “zzqxv”"].appears(within: 10)
        settledShot("\(tag)-nothing")
    }

    /// Screenshots: the screens with changed copy, in the session given by
    /// CORAL_TEST_DEBUG_TOKEN. Shots only; it fails only when a screen can't be reached.
    func testCopyScreens() throws {
        try debugLaunch(offline: false)
        let link = { (t: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", t)).firstMatch }
        let back = { self.app.navigationBars.buttons.firstMatch.tap() }
        XCTAssertTrue(app.staticTexts["New to you"].appears(within: 20)); shot("copy-home")
        tapButton("Account", timeout: 10)
        XCTAssertTrue(link("Playback").appears(within: 5)); link("Playback").tap()
        XCTAssertTrue(app.navigationBars["Playback"].appears(within: 5)); shot("copy-playback")
        XCTAssertTrue(link("Wi-Fi").appears(within: 5)); link("Wi-Fi").tap()
        XCTAssertTrue(app.navigationBars["Wi-Fi"].appears(within: 5)); shot("copy-quality")
        back(); XCTAssertTrue(app.navigationBars["Playback"].appears(within: 5))
        back(); XCTAssertTrue(link("Sessions").appears(within: 5)); link("Sessions").tap()
        XCTAssertTrue(app.navigationBars["Sessions"].appears(within: 5))
        _ = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' ago'")).firstMatch.appears(within: 5)
        let signOutAll = app.buttons["Sign out all other sessions"].firstMatch
        for _ in 0..<20 where !(signOutAll.exists && signOutAll.isHittable) { app.swipeUp() }
        shot("copy-sessions")
        back(); XCTAssertTrue(link("Equalizer").appears(within: 5)); link("Equalizer").tap()
        XCTAssertTrue(app.navigationBars["Equalizer"].appears(within: 5)); shot("copy-eq")
        back(); XCTAssertTrue(link("Downloads").appears(within: 5)); link("Downloads").tap()
        let removeAll = app.buttons["Remove all downloads"].firstMatch
        if removeAll.appears(within: 5) {
            if !removeAll.isHittable { app.swipeUp() }
            removeAll.tap()
            XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Frees '")).firstMatch.appears(within: 5))
            shot("copy-remove-all")
        }
        try debugLaunch(offline: true)
        let pill = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Offline'")).firstMatch
        XCTAssertTrue(pill.appears(within: 20)); pill.tap()
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Can’t reach'")).firstMatch.appears(within: 5))
        shot("copy-offline-info")
    }
}
