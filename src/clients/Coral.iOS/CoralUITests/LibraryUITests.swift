import XCTest

/// The library: artists, albums, the discography, collections and search.
final class LibraryUITests: CoralUITestCase {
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

    /// An untagged disc (0) is disc 1, so an album on discs 0 and 1 has no disc headers. Needs a fixture where
    /// Glass Hours' "Glass 3" is on disc 1 and the rest are untagged.
    func testUntaggedDiscIsDiscOne() throws {
        guard let token = env["CORAL_TEST_DEBUG_TOKEN"], let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs a debug session") }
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

    /// Favourites (three segments), Recently played, Tracks, and Home's Recently added.
    func testCollectionPages() {
        signIn()
        let backButton = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to'")).firstMatch
        func open(_ prefix: String) {
            let b = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch
            XCTAssertTrue(b.waitForExistence(timeout: 8), "no \(prefix)")
            b.tap()
            XCTAssertTrue(backButton.waitForExistence(timeout: 10), "\(prefix) didn't open")
            settle()
        }
        func back() {
            backButton.tap()
            XCTAssertTrue(backButton.waitForNonExistence(timeout: 10), "back didn't go back")
            settle()
        }
        tapButton("Playlists")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Favourites'")).firstMatch.waitForExistence(timeout: 10), "Playlists didn't open")
        settledShot("c-tab")
        open("Favourites")
        XCTAssertTrue(app.staticTexts["Favourites"].firstMatch.exists)
        shot("c-fav-tracks")
        app.buttons["segment-Albums"].tap(); settledShot("c-fav-albums")
        app.buttons["segment-Artists"].tap(); settledShot("c-fav-artists")
        back()
        open("Recently played"); shot("c-recent")
        back()
        open("Tracks")
        XCTAssertTrue(app.staticTexts.matching(NSPredicate(format: "label ENDSWITH ' tracks'")).firstMatch.waitForExistence(timeout: 20))
        settledShot("c-tracks")
        let field = app.textFields.firstMatch
        field.enter("a", in: app); settledShot("c-tracks-find")
        back()
        tapButton("Home")
        let added = app.buttons["home-recently-added"]
        XCTAssertTrue(added.waitForExistence(timeout: 8)); added.tap()
        XCTAssertTrue(backButton.waitForExistence(timeout: 10), "Recently added didn't open")
        XCTAssertTrue(app.staticTexts["Recently added"].firstMatch.exists)
        settledShot("c-added")
    }

    /// Go to album from a search track menu leaves search and opens the album.
    func testGoToAlbumFromSearch() throws {
        signIn()
        let albumName = try albumToPlay()
        let field = openSearch()
        field.enter(albumName, in: app)
        let more = trackMenus.firstMatch
        XCTAssertTrue(more.waitForExistence(timeout: 10), "no track with a menu in the results")
        more.tap()
        let go = app.buttons["Go to album"].firstMatch
        XCTAssertTrue(go.waitForExistence(timeout: 3), "no Go to album")
        go.tap()
        XCTAssertTrue(pagePlay.waitForExistence(timeout: 10), "the album page didn't open")
        XCTAssertTrue(waitUntil { !(field.exists && field.isHittable) }, "search stayed open")
        settledShot("go-to-album-from-search")
    }

    /// The search field sits 8pt under the safe area.
    func testSearchFieldPosition() {
        signIn()
        let field = app.textFields["Artists, albums, tracks"]
        for _ in 0..<3 where !field.exists { tapButton("Search"); _ = field.waitForExistence(timeout: 3) }
        if !field.waitForExistence(timeout: 5) { shot("search-field-missing"); XCTFail("no search field") }
        settle()
        print("SEARCH-FIELD-PROBE field \(field.frame) cancel \(app.buttons["Cancel"].firstMatch.frame) window \(app.windows.firstMatch.frame)")
        shot("search-field")
    }

    /// The genre most tracks share leads the album's details line.
    func testAlbumGenreFirst() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        let meta = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS ' tracks · '")).firstMatch
        XCTAssertTrue(meta.waitForExistence(timeout: 5), "no details line")
        print("GENRE-PROBE \(meta.label)")
        settledShot("album-genre")
    }

    /// A favourite set on Now playing shows in the album page's track menu at once.
    func testFavouriteIsShared() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let titleText = app.staticTexts["np-title"].firstMatch
        XCTAssertTrue(titleText.waitForExistence(timeout: 10))
        let title = titleText.label
        let heart = app.buttons.matching(NSPredicate(format: "label == 'Add to favourites' OR label == 'Remove from favourites'")).firstMatch
        XCTAssertTrue(heart.waitForExistence(timeout: 5))
        let wasOn = heart.label == "Remove from favourites"
        let expected = wasOn ? "Add to favourites" : "Remove from favourites"
        heart.tap()
        XCTAssertTrue(heart.wait(for: \.label, toEqual: expected, timeout: 5), "the heart didn't change")
        app.buttons["Close player"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 5), "the player didn't close")
        tapWhenReady(app.buttons["More options for \(title)"].firstMatch, "\(title)'s menu")
        XCTAssertTrue(app.buttons[expected].firstMatch.waitForExistence(timeout: 3), "the album's track menu didn't pick up the change")
        settledShot("fav-menu")
        // Play next and the other track menu items are there.
        XCTAssertTrue(app.buttons["Play next"].firstMatch.exists, "no Play next in the track menu")
        // Put it back, and wait until the menu reads as it did before.
        app.buttons[expected].firstMatch.tap()
        let before = wasOn ? "Remove from favourites" : "Add to favourites"
        XCTAssertTrue(app.buttons[expected].firstMatch.waitForNonExistence(timeout: 5), "the menu stayed open")
        tapWhenReady(app.buttons["More options for \(title)"].firstMatch, "\(title)'s menu")
        XCTAssertTrue(app.buttons[before].firstMatch.waitForExistence(timeout: 5), "the favourite wasn't put back")
    }
}
