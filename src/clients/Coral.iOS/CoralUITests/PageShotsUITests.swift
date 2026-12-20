import XCTest

/// Screenshot runs of the library pages and tabs, Settings, Search and the screens with changed copy. They save screens
/// for review and fail only when a screen can't be reached. Most run in the session of an earlier run (CORAL_TEST_NO_RESET=1).
final class PageShotsUITests: CoralUITestCase {
    /// Screenshots: album, artist and discography pages. Run with CORAL_TEST_NO_RESET=1 after a run that
    /// signed in. CORAL_TEST_ALBUM picks the album, CORAL_TEST_SCHEME the appearance, CORAL_TEST_TAG the shot prefix.
    func testShotsLibraryPages() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "lib"
        if app.textFields["server"].waitForExistence(timeout: 3) { signIn() }
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        settle()
        setTheme(scheme)
        let field = openSearch()
        field.enter(albumName, in: app)
        let album = albumHit(albumName)
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        settledShot("\(tag)-search")
        album.tap()
        XCTAssertTrue(pagePlay.waitForExistence(timeout: 10))
        settledShot("\(tag)-album")
        app.buttons["More options"].firstMatch.tap()
        let menuItem = app.buttons["Add to playlist"].firstMatch
        _ = menuItem.waitForExistence(timeout: 5)
        settledShot("\(tag)-album-menu")
        app.tap()
        _ = menuItem.waitForNonExistence(timeout: 5)
        settle()
        // CORAL_TEST_PLAY: play the album once so the artist page has "Your most played" and the album shows its playing track.
        if env["CORAL_TEST_PLAY"] != nil {
            pagePlay.tap()
            if app.buttons["Close player"].waitForExistence(timeout: 10) { settle(); app.buttons["Close player"].tap() }
            _ = app.buttons["Open now playing"].waitForExistence(timeout: 10)
            settledShot("\(tag)-album-playing")
        }
        let w = app.windows.firstMatch
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.25)))
        settledShot("\(tag)-album-scrolled1")
        for _ in 0..<4 { app.swipeUp(velocity: .fast) }
        settledShot("\(tag)-album-similar")
        for _ in 0..<6 { app.swipeDown(velocity: .fast) }
        settle()
        let artist = try albumArtist()
        app.buttons[artist].firstMatch.tap()
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.waitForExistence(timeout: 10), "the artist page didn't open")
        settledShot("\(tag)-artist")
        if env["CORAL_TEST_PLAY"] != nil {
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)))
            settledShot("\(tag)-artist-mostplayed")
        }
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)))
        settledShot("\(tag)-artist-scrolled1")
        app.swipeUp(velocity: .fast); settledShot("\(tag)-artist-scrolled2")
        for _ in 0..<4 { app.swipeDown(velocity: .fast) }
        settle()
        app.buttons["See discography"].firstMatch.tap()
        let showAll = app.buttons["Show all releases"].firstMatch
        XCTAssertTrue(app.buttons["EPs"].firstMatch.waitForExistence(timeout: 10), "the discography didn't open")
        settledShot("\(tag)-disco")
        app.swipeUp(); settledShot("\(tag)-disco-scrolled")
        for _ in 0..<3 { app.swipeDown(velocity: .fast) }
        settle()
        app.buttons["EPs"].firstMatch.tap()
        _ = showAll.waitForExistence(timeout: 5)
        settledShot("\(tag)-disco-eps")
        showAll.tap()
        _ = showAll.waitForNonExistence(timeout: 5)
        app.buttons["Grid"].firstMatch.tap(); settledShot("\(tag)-disco-grid")
        app.buttons["List"].firstMatch.tap(); settle()
    }

    /// Screenshots: the Artists and Albums tabs in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsLibraryTabs() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "tabs"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); settle()
        setTheme(scheme)
        let sortItem = app.buttons["Downloaded only"].firstMatch
        tapButton("Artists")
        XCTAssertTrue(app.buttons["sort-artists"].firstMatch.waitForExistence(timeout: 10), "Artists didn't open")
        settledShot("\(tag)-artists")
        app.buttons["sort-artists"].firstMatch.tap()
        XCTAssertTrue(sortItem.waitForExistence(timeout: 5), "the sort menu didn't open")
        settledShot("\(tag)-artists-sort")
        app.tap()
        XCTAssertTrue(sortItem.waitForNonExistence(timeout: 5), "the sort menu stayed open")
        tapButton("Albums")
        XCTAssertTrue(app.buttons["sort-albums"].firstMatch.waitForExistence(timeout: 10), "Albums didn't open")
        settle()
        app.buttons["Grid"].firstMatch.tap(); settledShot("\(tag)-albums-grid")
        app.buttons["List"].firstMatch.tap(); settledShot("\(tag)-albums-list")
        app.buttons["sort-albums"].firstMatch.tap()
        XCTAssertTrue(sortItem.waitForExistence(timeout: 5), "the sort menu didn't open")
        settledShot("\(tag)-albums-sort")
    }

    /// Screenshots: the Settings sheet in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsSettings() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "set"
        let link = { (t: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", t)).firstMatch }
        /// Back one page in Settings, then wait for the screen to be still.
        func back() { app.navigationBars.buttons.firstMatch.tap(); settle() }
        func open(_ t: String) {
            tapWhenReady(link(t), "\(t) in Settings")
            settle()
        }
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); settle()
        app.buttons["Account"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Done"].firstMatch.waitForExistence(timeout: 5), "Settings didn't open")
        settledShot("\(tag)-settings0")
        open("Appearance")
        tapWhenReady(app.buttons[scheme].firstMatch, "\(scheme) in Appearance")
        settledShot("\(tag)-appearance")
        back(); shot("\(tag)-settings")
        open("Playback"); shot("\(tag)-playback")
        open("Mobile data"); shot("\(tag)-mobile")
        back()
        back()
        // Sessions: open, slide another session left (never tap Sign out), then the sign-out-all dialog (Cancel).
        open("Sessions")
        _ = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' ago'")).firstMatch.waitForExistence(timeout: 5)
        settledShot("\(tag)-sessions")
        let others = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' ago'")).allElementsBoundByIndex.filter { $0.isHittable }
        if let r = others.first {
            r.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.45, dy: 0.5)))
            settledShot("\(tag)-sessions-swipe")
            r.coordinate(withNormalizedOffset: CGVector(dx: 0.2, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0.5)))
            settle()
        }
        let all = app.buttons["Sign out all other sessions"].firstMatch
        if all.exists {
            all.tap()
            _ = app.buttons["Cancel"].waitForExistence(timeout: 5)
            settledShot("\(tag)-sessions-all")
            if app.buttons["Cancel"].exists { app.buttons["Cancel"].firstMatch.tap() } else { app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.2)).tap() }
            _ = app.buttons["Cancel"].waitForNonExistence(timeout: 5)
            settle()
        }
        if !link("Music folders").exists { back() }
        if !link("Music folders").exists { back() }
        // Admin: Music folders (no scan) and Sound analysis.
        if link("Music folders").exists {
            open("Music folders"); shot("\(tag)-folders")
            back()
            open("Sound analysis"); shot("\(tag)-analysis")
            back()
        }
        open("Equalizer"); shot("\(tag)-settings-eq")
        back()
        // Downloads, and Remove all's dialog (Cancel).
        open("Downloads"); shot("\(tag)-downloads")
        app.swipeUp(); settledShot("\(tag)-downloads-bottom")
        let removeAll = app.buttons["Remove all downloads"].firstMatch
        if removeAll.exists {
            removeAll.tap()
            _ = app.buttons["Cancel"].waitForExistence(timeout: 5)
            settledShot("\(tag)-downloads-removeall")
            if app.buttons["Cancel"].exists { app.buttons["Cancel"].firstMatch.tap() } else { app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap() }
            _ = app.buttons["Cancel"].waitForNonExistence(timeout: 5)
            settle()
        }
        app.swipeDown(); settle()
        if !link("Equalizer").exists { back() }
        app.swipeUp(); settledShot("\(tag)-settings-bottom")
        app.swipeDown(); settle()
        app.buttons.matching(NSPredicate(format: "label ENDSWITH 'Account' AND label != 'Account'")).firstMatch.tap(); settledShot("\(tag)-account")
        open("Change password"); shot("\(tag)-password")
    }

    /// Screenshots: Search recent, results and nothing found, in the current session (CORAL_TEST_NO_RESET=1).
    func testShotsSearch() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "search"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); settle()
        setTheme(scheme)
        let field = openSearch()
        settledShot("\(tag)-recent")
        // Results: the first word of the library's artist.
        let query = try albumArtist().split(separator: " ").first.map(String.init) ?? "a"
        field.enter(query, in: app)
        _ = app.buttons.matching(NSPredicate(format: "label CONTAINS[c] %@", query)).firstMatch.waitForExistence(timeout: 10)
        settledShot("\(tag)-results")
        app.swipeUp(); settledShot("\(tag)-results-scrolled")
        app.buttons["Clear search"].firstMatch.tap()
        _ = waitUntil(timeout: 5) { (field.value as? String ?? "") != query }
        field.enter("zzqxv", in: app)
        _ = app.staticTexts["No results for “zzqxv”"].waitForExistence(timeout: 10)
        settledShot("\(tag)-nothing")
    }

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
