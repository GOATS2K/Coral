import XCTest

/// Screenshot runs: they save screens for review and fail only when a screen can't be reached.
final class ShotsUITests: CoralUITestCase {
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
        XCTAssertTrue(app.buttons["Pause " + album].firstMatch.waitForExistence(timeout: 10), "the album didn't start")
        settledShot("album")
        app.swipeUp()
        settledShot("album-scrolled")
        openNowPlaying()
        settledShot("now-playing")
        app.buttons["np-more"].tap()
        let closeOptions = app.buttons["Close options"].firstMatch
        XCTAssertTrue(closeOptions.waitForExistence(timeout: 5), "More options didn't open")
        settledShot("now-playing-more")
        closeOptions.tap()
        XCTAssertTrue(closeOptions.waitForNonExistence(timeout: 5), "More options stayed open")
        app.buttons["Play on"].firstMatch.tap()
        let closePlayOn = app.descendants(matching: .any)["Close Play on"].firstMatch
        XCTAssertTrue(closePlayOn.waitForExistence(timeout: 5), "Play on didn't open")
        settledShot("now-playing-play-on")
        closePlayOn.tap()
        XCTAssertTrue(closePlayOn.waitForNonExistence(timeout: 5), "Play on stayed open")
        app.swipeUp()
        settledShot("now-playing-scrolled")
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

    /// The bugs from the user's screenshots: an artist opened from search stays open; picking another
    /// track while one plays keeps the playing state; More like this has no tracks from the playing album and
    /// every row has a ··· menu.
    func testScreenshotBugs() throws {
        signIn()
        let artist = try albumArtist()
        let albumName = try albumToPlay()
        // Search from the Artists tab, open the artist from Top result.
        tapButton("Artists")
        XCTAssertTrue(app.buttons["sort-artists"].firstMatch.waitForExistence(timeout: 10), "Artists didn't open")
        tapButton("Search")
        let field = searchField
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.enter(artist, in: app)
        let top = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Top result: " + artist)).firstMatch
        XCTAssertTrue(top.waitForExistence(timeout: 10))
        top.tap()
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.waitForExistence(timeout: 10), "the artist page didn't open")
        settledShot("bug-artist")
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.exists, "the artist page closed again")

        // Play the album, then pick another track while it plays.
        tapButton("Search")
        XCTAssertTrue(field.waitForExistence(timeout: 5))
        field.tap(); field.typeText(XCUIKeyboardKey.delete.rawValue.repeated(artist.count + 2) + albumName)
        let album = albumHit(albumName)
        XCTAssertTrue(album.waitForExistence(timeout: 10))
        album.tap()
        XCTAssertTrue(app.buttons["Play \(albumName)"].firstMatch.waitForExistence(timeout: 10), "the album page didn't open")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        // Play keeps the album page; the mini player opens Now playing.
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch
        XCTAssertTrue(title.waitForExistence(timeout: 10))
        let third = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "3, ")).firstMatch
        XCTAssertTrue(third.waitForExistence(timeout: 10))
        let before = title.label
        third.tap()
        XCTAssertTrue(waitForLabel(of: title, toLeave: before), "the third track didn't start")
        XCTAssertTrue(app.buttons["np-play"].wait(for: \.label, toEqual: "Pause", timeout: 10), "playing, but the play button says Play")
        settledShot("bug-switched")

        // More like this: nothing from this album, and a ··· on each row.
        app.swipeUp(); settledShot("bug-similar")
        let menus = trackMenus
        XCTAssertTrue(waitUntil { menus.count > 5 }, "More like this rows have no menu")
        let sameAlbum = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", "· " + albumName))
        XCTAssertEqual(sameAlbum.count, 0, "More like this lists tracks from the playing album")
    }

    /// Screenshots: Now playing for one album in one appearance (CORAL_TEST_ALBUM, CORAL_TEST_SCHEME, CORAL_TEST_TAG).
    func testShotsNowPlaying() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "g"
        if env["CORAL_TEST_NO_RESET"] == nil { signIn() } else { XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20)); settle() }
        setTheme(scheme)
        shot("\(tag)-home")
        openAlbum(albumName)
        pagePlay.tap()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        settledShot("\(tag)-np")
        if env["CORAL_TEST_PLAYON"] != nil {
            app.buttons["Play on"].firstMatch.tap()
            let closePlayOn = app.descendants(matching: .any)["Close Play on"].firstMatch
            XCTAssertTrue(closePlayOn.waitForExistence(timeout: 5), "Play on didn't open")
            settledShot("\(tag)-playon")
            closePlayOn.tap()
            XCTAssertTrue(closePlayOn.waitForNonExistence(timeout: 5), "Play on stayed open")
        }
        let closeOptions = app.buttons["Close options"].firstMatch
        (app.buttons.matching(identifier: "More options").allElementsBoundByIndex.last { $0.isHittable } ?? app.buttons["More options"].firstMatch).tap()
        XCTAssertTrue(closeOptions.waitForExistence(timeout: 5), "More options didn't open")
        settledShot("\(tag)-menu")
        if env["CORAL_TEST_EQ"] != nil {
            app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Equalizer")).allElementsBoundByIndex.last { $0.isHittable }?.tap()
            XCTAssertTrue(app.navigationBars["Equalizer"].waitForExistence(timeout: 5), "the Equalizer didn't open")
            settle()
            // Existing installs keep stored curves: make sure this device's curve is on.
            let devSwitch = app.switches["Equalizer on for this device"].firstMatch
            if devSwitch.exists, (devSwitch.value as? String) == "0" { devSwitch.tap(); _ = waitUntil { devSwitch.value as? String == "1" } }
            let auto = app.switches["Automatic preamp"].firstMatch
            if auto.exists, (auto.value as? String) == "0" { auto.tap(); _ = waitUntil { auto.value as? String == "1" } }
            settledShot("\(tag)-eq")
            // Hold the 125 Hz point at +6 dB for 8 s; the host takes simctl screenshots meanwhile.
            let b31 = app.descendants(matching: .any).matching(NSPredicate(format: "label == %@", "31 Hz")).firstMatch
            if b31.exists {
                let o = b31.frame.origin
                let origin = app.coordinate(withNormalizedOffset: .zero)
                let start = origin.withOffset(CGVector(dx: o.x + 86, dy: o.y + 96))
                let end = origin.withOffset(CGVector(dx: o.x + 86, dy: o.y + 59))
                start.press(forDuration: 0.5, thenDragTo: end, withVelocity: 40, thenHoldForDuration: 10)
            }
            settledShot("\(tag)-eq-after-drag")
            // Automatic preamp off.
            if auto.exists {
                let was = auto.value as? String ?? ""
                auto.tap(); _ = waitForValue(of: auto, toLeave: was); settledShot("\(tag)-eq-manual")
                auto.tap(); _ = waitUntil { auto.value as? String == was }
            }
            app.swipeUp(); settledShot("\(tag)-eq-scrolled")
            // Another device's page: back link reads "Equalizer".
            let other = app.buttons.matching(NSPredicate(format: "label CONTAINS ','")).allElementsBoundByIndex.last { $0.isHittable && $0.frame.minY > 300 }
            if let other {
                other.tap(); settledShot("\(tag)-eq-other")
                app.navigationBars.buttons.firstMatch.tap(); settle()
            }
            return
        }
        closeOptions.tap()
        XCTAssertTrue(closeOptions.waitForNonExistence(timeout: 5), "More options stayed open")
        app.swipeUp(); settledShot("\(tag)-scrolled")
        if env["CORAL_TEST_DRAGPROBE"] != nil {
            // Which part of the panel scrolls: a slow drag from the title area, then one from the Up next rows.
            let w = app.windows.firstMatch
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.55)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35)))
            settledShot("\(tag)-probe-title")
            w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.88)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)))
            settledShot("\(tag)-probe-rows")
        }
        if env["CORAL_TEST_QUEUE"] != nil {
            let row = { (t: String) in self.app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", t)).allElementsBoundByIndex.first { $0.isHittable } }
            let backToPlayer = app.buttons["Back to now playing"].firstMatch, seeAll = app.buttons["See all of the queue"].firstMatch
            // The full queue. Move the 3rd track above the 2nd, then remove it (neither is playing), then clear.
            // The library pick has three tracks, so all three shots come out.
            seeAll.tap()
            XCTAssertTrue(backToPlayer.waitForExistence(timeout: 5), "the queue didn't open")
            settledShot("\(tag)-queue")
            let picked = try TestLibrary.album(env)
            if let ta = picked.track(2), let tb = picked.track(1), let a = row(ta), let b = row(tb) {
                a.press(forDuration: 1.2, thenDragTo: b); settledShot("\(tag)-queue-moved")
            }
            if let t = picked.track(2), let r = row(t) {
                r.swipeLeft(); settledShot("\(tag)-queue-swipe")
                // The Remove block bleeds past the screen edge, so tap its visible part.
                app.windows.firstMatch.coordinate(withNormalizedOffset: CGVector(dx: 0.9, dy: 0)).withOffset(CGVector(dx: 0, dy: r.frame.midY)).tap()
                _ = waitUntil { row(t) == nil }
                settledShot("\(tag)-queue-removed")
            }
            backToPlayer.tap()
            XCTAssertTrue(seeAll.waitForExistence(timeout: 5), "Now playing didn't come back")
            settledShot("\(tag)-after-edit")
            // Slide an Up next song left to show Remove.
            if let t = picked.track(1), let r = row(t) {
                r.coordinate(withNormalizedOffset: CGVector(dx: 0.8, dy: 0.5)).press(forDuration: 0.05, thenDragTo: r.coordinate(withNormalizedOffset: CGVector(dx: 0.45, dy: 0.5)))
                settledShot("\(tag)-upnext-swipe")
            }
            seeAll.tap()
            XCTAssertTrue(backToPlayer.waitForExistence(timeout: 5), "the queue didn't open")
            app.buttons["Clear the queue"].firstMatch.tap(); settledShot("\(tag)-queue-cleared")
            backToPlayer.tap()
            XCTAssertTrue(backToPlayer.waitForNonExistence(timeout: 5), "the queue stayed open")
            settledShot("\(tag)-after-clear")
            return
        }
        for _ in 0..<6 { app.swipeUp(velocity: .fast) }
        settledShot("\(tag)-end")
        app.buttons["Back to the top"].tap()
        let play = app.buttons["np-play"]
        XCTAssertTrue(waitUntil(timeout: 5) { play.isHittable }, "Back to the top didn't scroll up")
        settle()
        play.tap(); XCTAssertTrue(play.wait(for: \.label, toEqual: "Play", timeout: 5)); settledShot("\(tag)-paused")
        play.tap(); XCTAssertTrue(play.wait(for: \.label, toEqual: "Pause", timeout: 5))
        app.buttons["Close player"].tap()
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 5), "the player didn't close")
        settledShot("\(tag)-mini")
    }

    /// Screenshots: Home scrolled (inline bar) with the mini player, in the current session.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in. CORAL_TEST_ALBUM picks what plays.
    func testShotsHomeScrolled() throws {
        let albumName = try albumToPlay()
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        let tag = env["CORAL_TEST_TAG"] ?? "h"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        settle()
        setTheme(scheme)
        openAlbum(albumName)
        pagePlay.tap()
        XCTAssertTrue(app.otherElements["Seek"].waitForExistence(timeout: 10))
        settledShot("\(tag)-np")
        let closeOptions = app.buttons["Close options"].firstMatch
        app.buttons["More options"].firstMatch.tap()
        XCTAssertTrue(closeOptions.waitForExistence(timeout: 5), "More options didn't open")
        settledShot("\(tag)-menu")
        closeOptions.tap()
        XCTAssertTrue(closeOptions.waitForNonExistence(timeout: 5), "More options stayed open")
        app.buttons["Close player"].tap()
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 5), "the player didn't close")
        app.tabBars.buttons["Home"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Recently added"].waitForExistence(timeout: 10), "Home didn't open")
        settledShot("\(tag)-home")
        let w = app.windows.firstMatch
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.35)))
        settledShot("\(tag)-home-scrolled")
        w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)).press(forDuration: 0.05, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3)))
        settledShot("\(tag)-home-scrolled2")
    }

    /// Screenshots: pull to search held mid-pull and armed, for host-side screenshots (simctl) during the holds.
    /// Run with CORAL_TEST_NO_RESET=1 after a run that signed in.
    func testShotsPullToSearch() throws {
        let scheme = env["CORAL_TEST_SCHEME"] ?? "Dark"
        XCTAssertTrue(app.buttons["Account"].firstMatch.waitForExistence(timeout: 20))
        settle()
        setTheme(scheme)
        let w = app.windows.firstMatch
        let top = w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)), withVelocity: 300, thenHoldForDuration: 5)
        settle()
        top.press(forDuration: 0.1, thenDragTo: w.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)), withVelocity: 300, thenHoldForDuration: 5)
        settledShot("pull-after-\(scheme)")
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
        settle()
        setTheme(scheme)
        openAlbum(albumName)
        let row = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", trackName)).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 5))
        row.tap()
        // The track can't play: Coral offers Skip.
        let skip = app.buttons["Skip"]
        _ = skip.waitForExistence(timeout: 15)
        settledShot("\(tag)-np")
        if skip.exists { shot("\(tag)-skip-found") }
    }

}
