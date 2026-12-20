import XCTest

/// Offline: the library from what is on the phone, Downloaded only, offline artist pages.
final class OfflineUITests: CoralUITestCase {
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

    /// Offline artist pages come from what's downloaded, like offline search: Juno Park is only credited on a track
    /// of the Summer Sampler compilation, so the page lists it under "Appears in"; Charli Brix is Glass Hours' album
    /// artist, so it's under Releases. Needs the scratch data (5042) and a debug session.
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

    /// Offline (forced with -uitest-offline) lists the whole collection and greys what has no files on
    /// the phone. One track of the test album is downloaded, then: the tabs, search (the Offline pill under the
    /// filters), and the album page (every track, "1 of N tracks downloaded").
    func testOfflineLibrary() throws {
        signIn()
        let albumName = try albumToPlay()
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        func openAlbum(shotFirst: String? = nil) {
            let field = openSearch()
            field.enter(albumName, in: app)
            let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", albumName + " by", "Top result: " + albumName)).firstMatch
            XCTAssertTrue(album.waitForExistence(timeout: 10))
            if let shotFirst { settledShot(shotFirst) }
            album.tap()
            XCTAssertTrue(menus.element(boundBy: 1).waitForExistence(timeout: 10), "the album page didn't open")
            settle()
        }
        openAlbum()
        XCTAssertTrue(menus.element(boundBy: 1).waitForExistence(timeout: 10))
        menus.element(boundBy: 1).tap()
        if app.buttons["Download"].waitForExistence(timeout: 3) {
            app.buttons["Download"].firstMatch.tap()
            if app.buttons["download-confirm"].waitForExistence(timeout: 3) { app.buttons["download-confirm"].tap() }
            XCTAssertTrue(waitForTrackDownloaded(menus.element(boundBy: 1)), "the track didn't finish downloading")
        } else {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()  // already downloaded: close the menu
        }

        app.terminate()
        app.launchArguments = ["-uitest-offline"]
        app.launch()
        let greyed = app.descendants(matching: .any).matching(NSPredicate(format: "value == 'Not downloaded'"))
        XCTAssertTrue(app.buttons["Offline"].firstMatch.waitForExistence(timeout: 20), "no Offline pill")
        settledShot("offline-home")
        tapButton("Albums")
        XCTAssertTrue(app.buttons["sort-albums"].firstMatch.waitForExistence(timeout: 10), "Albums didn't open")
        XCTAssertTrue(greyed.firstMatch.waitForExistence(timeout: 10), "nothing greyed on the Albums tab")
        settledShot("offline-albums")
        XCTAssertGreaterThan(greyed.count, 0, "nothing greyed on the Albums tab")
        tapButton("Artists")
        XCTAssertTrue(app.buttons["sort-artists"].firstMatch.waitForExistence(timeout: 10), "Artists didn't open")
        settledShot("offline-artists")
        tapButton("Playlists")
        XCTAssertTrue(app.staticTexts["Your playlists"].waitForExistence(timeout: 10), "offline Playlists hides the library rows")
        settledShot("offline-playlists")
        XCTAssertTrue(app.staticTexts["Your playlists"].exists, "offline Playlists hides the library rows")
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
}
