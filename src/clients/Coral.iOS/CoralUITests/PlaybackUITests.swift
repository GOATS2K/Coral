import XCTest

/// Playing music: Now playing, its controls, More like this, autoplay, radio, the lock screen.
final class PlaybackUITests: CoralUITestCase {
    func testBrowsePlayAndControl() throws {
        let albumName = try albumToPlay(), artist = try albumArtist()
        signIn()
        settledShot("01-home")

        // Swipe through the hub sections.
        let pages = app.scrollViews.firstMatch
        pages.swipeLeft(); settledShot("02-artists")
        pages.swipeLeft(); settledShot("03-albums")
        pages.swipeLeft(); settledShot("04-playlists")
        tapButton("Home")
        settle()

        // Pull down to search.
        let start = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.3))
        start.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.75)))
        let field = app.textFields["Artists, albums, tracks"]
        XCTAssertTrue(field.appears(within: 5), "pull to search did not open search")
        field.typeText(albumName)
        // A lone match shows as the Top result card.
        let album = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ OR label BEGINSWITH %@", "\(albumName) by \(artist)", "Top result: " + albumName)).firstMatch
        XCTAssertTrue(album.appears(within: 10))
        settledShot("05-search")
        album.tap()

        // Album sleeve.
        XCTAssertTrue(pagePlay.appears(within: 10))
        settledShot("06-album")
        app.swipeUp(); settledShot("07-album-scrolled")
        app.swipeDown(); settle()

        // Play, then open Now playing from the mini player: time advances.
        pagePlay.tap()
        openNowPlaying()
        let seek = app.otherElements["Seek"]
        XCTAssertTrue(seek.appears(within: 10))
        let started = waitUntil(timeout: 20) { !(seek.value as? String ?? "0:00 of").hasPrefix("0:00 of") }
        let v1 = seek.value as? String ?? ""
        XCTAssertTrue(started, "nothing played: \(v1)")
        settledShot("08-now-playing")
        XCTAssertTrue(waitForValue(of: seek, toLeave: v1), "playback position did not advance (\(v1))")

        // Next track changes the title.
        let title = app.staticTexts["np-title"].firstMatch
        let before = title.label
        app.buttons["np-next"].tap()
        XCTAssertTrue(waitForLabel(of: title, toLeave: before), "Next didn't change the track")
        settledShot("09-next-track")

        // More options opens the track menu; tapping outside closes it.
        app.buttons["np-more"].tap()
        let goToAlbum = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", "Go to album")).firstMatch
        XCTAssertTrue(goToAlbum.appears(within: 3), "More options menu did not open")
        settledShot("09b-more-options")
        app.buttons["Close options"].firstMatch.tap()
        XCTAssertTrue(goToAlbum.disappears(within: 5), "More options stayed open")

        // Scroll the sheet: compact header and the up next list, then all the way to the end.
        app.swipeUp(); settledShot("10-now-playing-scrolled")
        for _ in 0..<6 { app.swipeUp(velocity: .fast) }
        settledShot("10b-now-playing-end")
        // Pull past the end: the glass must stay stuck to the bottom.
        let low = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.8))
        low.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.45)), withVelocity: .slow, thenHoldForDuration: 0.6)
        shot("10c-now-playing-overscroll-end")
        // Back to the top from the compact header (swiping down past the top would close the player).
        app.buttons["Back to the top"].tap()
        let play = app.buttons["np-play"]
        XCTAssertTrue(waitUntil(timeout: 5) { play.isHittable }, "Back to the top didn't scroll up")
        settle()

        // Pause.
        XCTAssertTrue(play.wait(for: \.label, toEqual: "Pause", timeout: 5), "not playing: \(play.label)")
        play.tap()
        XCTAssertTrue(play.wait(for: \.label, toEqual: "Play", timeout: 5), "pause did not pause")
        settledShot("11-paused")
        play.tap()
        XCTAssertTrue(play.wait(for: \.label, toEqual: "Pause", timeout: 5), "play did not play")

        // Pull down on the art: the player closes.
        let art = app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.22))
        art.press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.6)))
        XCTAssertTrue(app.buttons["Open now playing"].appears(within: 5), "pulling down on the art did not close the player")
        XCTAssertTrue(app.buttons["Close player"].disappears(within: 5), "now playing is still on screen after closing")
        settledShot("12-mini-player")

        // The close button works too.
        app.buttons["Open now playing"].tap()
        XCTAssertTrue(app.buttons["Close player"].appears(within: 5), "now playing didn't open")
        settle()
        app.buttons["Close player"].tap()
        XCTAssertTrue(app.buttons["Open now playing"].appears(within: 5))
        XCTAssertTrue(app.buttons["Close player"].disappears(within: 5), "now playing is still on screen after closing")
        settledShot("12b-after-close")

        // Artist page from the album.
        app.buttons[artist].firstMatch.tap()
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.appears(within: 10), "the artist page didn't open")
        settledShot("13-artist")
        tapBack()
        XCTAssertTrue(app.buttons["Play \(artist)"].firstMatch.disappears(within: 10), "back didn't leave the artist page")
        tapBack()
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to '")).firstMatch.disappears(within: 10), "back didn't leave the album page")
        settledShot("14-home-after-play")

        // Account sheet, then Appearance › Dark.
        app.buttons["Account"].firstMatch.tap()
        let done = app.buttons["Done"].firstMatch
        XCTAssertTrue(done.appears(within: 5), "the account sheet didn't open")
        settledShot("15-account")
        tapWhenReady(app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Appearance")).firstMatch, "Appearance in Settings")
        tapWhenReady(app.buttons["Dark"].firstMatch, "Dark in Appearance")
        settledShot("16-account-dark")
        // Closed when the hub's Account button can be tapped again.
        let account = app.buttons["Account"].firstMatch
        app.swipeDown(velocity: .fast)
        if !waitUntil(timeout: 3, { account.isHittable }) {
            // The sheet stayed: back to its first page and Done.
            if !done.exists { app.navigationBars.buttons.firstMatch.tap() }
            tapWhenReady(done, "Done in Settings")
        }
        XCTAssertTrue(waitUntil(timeout: 5) { account.isHittable }, "the account sheet stayed open")
        settledShot("17-home-dark")

        // Lock the device: the lock screen should show Coral's now playing controls.
        lockAndWake()
        shot("18-lock-screen")
        unlock()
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
        let loaded = app.staticTexts["Recently added"].appears(within: 20)
        shot("radio-launch")
        XCTAssertTrue(loaded, "the library didn't load")

        // No similar tracks: the queue stays empty and the notice says so.
        openTrackMenu(none)
        tapButton("Start radio", timeout: 5)
        XCTAssertTrue(app.staticTexts["No similar tracks yet"].appears(within: 10), "no 404 notice")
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
        XCTAssertTrue(from.appears(within: 5), "no Playing from line")
        shot("radio-now-playing")
        from.tap()
        XCTAssertTrue(app.buttons["More options"].firstMatch.appears(within: 10), "the album didn't open")
        shot("radio-album")
    }

    /// The album the queue was started from shows Pause; it pauses and resumes in place, and Play next
    /// doesn't change the context.
    func testPlayingContextPause() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        settledShot("playing-context-idle")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        let pause = app.buttons["Pause \(albumName)"].firstMatch
        XCTAssertTrue(pause.appears(within: 10), "Play didn't become Pause")
        settledShot("playing-context-playing")
        pause.tap()
        let resume = app.buttons["Play \(albumName)"].firstMatch
        XCTAssertTrue(resume.appears(within: 5), "Pause didn't go back to Play")
        settledShot("playing-context-paused")
        resume.tap()
        XCTAssertTrue(pause.appears(within: 5), "Play didn't resume")
        tapWhenReady(trackMenus.element(boundBy: 2), "the third track's menu")
        tapWhenReady(app.buttons["Play next"].firstMatch, "Play next in the track menu")
        XCTAssertTrue(app.staticTexts["Playing next"].appears(within: 3), "no Playing next pill")
        XCTAssertTrue(pause.exists, "Play next changed the context")
    }

    /// Shuffle plays every track once in one random order, then autoplay carries on.
    func testShuffleThenAutoplay() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Shuffle \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch
        var heard: [String] = []
        for step in 0..<5 {
            XCTAssertTrue(title.appears(within: 5))
            heard.append(title.label)
            settledShot("sh-\(step)")
            app.buttons["np-next"].tap()
            XCTAssertTrue(waitForLabel(of: title, toLeave: heard.last ?? ""), "Next didn't change the track")
        }
        print("SHUFFLE-ORDER \(heard)")
        XCTAssertEqual(Set(heard).count, 5, "shuffle repeated a track: \(heard)")
        app.swipeUp(); settledShot("sh-after")
        let rec = app.buttons.matching(NSPredicate(format: "selected == true AND NOT (label MATCHES %@)", "^[0-9]+, .*")).firstMatch
        XCTAssertTrue(rec.appears(within: 5), "autoplay didn't continue after the shuffled queue")
    }

    /// The last track of an album hands over to More like this; the playing recommendation is highlighted.
    func testAutoplay() throws {
        signIn()
        let albumName = try albumToPlay()
        // The album's last track; CORAL_TEST_REC names the first recommendation, else any highlighted row counts.
        guard let last = try env["CORAL_TEST_LAST"] ?? TestLibrary.album(env).tracks.last?.title else { throw XCTSkip("\(albumName) has no tracks.") }
        let firstRec = env["CORAL_TEST_REC"]
        openAlbum(albumName)
        // The last track can be far down a long album: the list draws its rows as they scroll into view.
        let row = app.buttons.matching(NSPredicate(format: "label CONTAINS %@", last)).firstMatch
        scrollTo(row, swipes: 10)
        XCTAssertTrue(row.appears(within: 10), "no \(last) on the album page")
        row.tap()
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch
        XCTAssertTrue(waitUntil { title.label == last }, "the last track isn't playing: \(title.label)")
        settledShot("ap-last")
        // Autoplay lines up its track once More like this has loaded: scroll down to its rows, then back up.
        // More like this sits under Up next, which lists the whole album, the tracks played before included.
        let similar = app.buttons.matching(identifier: "similar-row").firstMatch
        scrollTo(similar, swipes: 8)
        XCTAssertTrue(similar.appears(within: 20), "no More like this rows")
        if !app.buttons["np-next"].isHittable { app.buttons["Back to the top"].firstMatch.tap() }
        XCTAssertTrue(waitUntil(timeout: 5) { self.app.buttons["np-next"].isHittable }, "Next isn't on screen")
        app.buttons["np-next"].tap()
        XCTAssertTrue(waitForLabel(of: title, toLeave: last), "Next didn't move on from the last track")
        app.swipeUp(); settle()
        // The first recommendation plays and is highlighted in More like this.
        let rec = firstRec.map { app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", $0)).firstMatch }
            ?? app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label ENDSWITH ', Playing'")).firstMatch
        if !rec.appears(within: 5) { print("TREE-START"); print(app.debugDescription); print("TREE-END") }
        shot("ap-playing")
        XCTAssertTrue(rec.isSelected, "the first recommendation isn't the one playing")
    }

    /// Each VoiceOver band element sits on its own dot, so a press at the 1 kHz
    /// element's centre moves 1 kHz and leaves 2 kHz alone. Needs a debug session.
    func testEqBandElementsOnTheirDots() throws {
        try debugLaunch(offline: false)
        tapButton("Account", timeout: 20)
        let link = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Equalizer'")).firstMatch
        XCTAssertTrue(link.appears(within: 5)); link.tap()
        XCTAssertTrue(app.navigationBars["Equalizer"].appears(within: 5))
        let on = app.switches["Equalizer on for this device"].firstMatch
        if on.appears(within: 5), on.value as? String != "1" { on.tap() }
        let k1 = app.descendants(matching: .any)["1 kHz"].firstMatch, k2 = app.descendants(matching: .any)["2 kHz"].firstMatch
        XCTAssertTrue(k1.appears(within: 5) && k2.exists)
        let before1 = k1.value as? String, before2 = k2.value as? String
        let start = k1.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.5))
        start.press(forDuration: 0.1, thenDragTo: start.withOffset(CGVector(dx: 0, dy: -30)))
        let moved = expectation(for: NSPredicate(format: "value != %@", before1 ?? ""), evaluatedWith: k1)
        wait(for: [moved], timeout: 3)
        XCTAssertEqual(k2.value as? String, before2, "a press on 1 kHz moved 2 kHz")
        app.buttons["Reset"].firstMatch.tap()
    }

    /// Lock screen / Control Center: Coral's Now Playing controls drive the player.
    func testLockScreenControls() throws {
        // Sign-in through the UI is covered by the other tests; start signed in.
        let picked = try TestLibrary.album(env)
        guard let first = picked.track(0), let second = picked.track(1) else { throw XCTSkip("\(picked.name) has fewer than two tracks.") }
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_SERVER"] ?? "http://localhost:5032"
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = env["CORAL_TEST_TOKEN"] ?? env["CORAL_TEST_DEBUG_TOKEN"] ?? ""
        app.launch()
        XCTAssertTrue(app.buttons["Search"].firstMatch.appears(within: 15))
        openAlbum(picked.name)
        app.buttons["Play \(picked.name)"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Pause \(picked.name)"].firstMatch.appears(within: 10), "the album didn't start")

        lockAndWake()
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        shot("19-lock")
        print("LOCK SCREEN TREE: \(springboard.debugDescription)")
        let labels = "see tree above"
        XCTAssertTrue(springboard.staticTexts.containing(NSPredicate(format: "label CONTAINS %@", first)).firstMatch.appears(within: 10)
                      || springboard.otherElements.containing(NSPredicate(format: "label CONTAINS %@", first)).firstMatch.exists, "lock screen shows no now playing")
        shot("20-lock-before")

        let pause = springboard.buttons["Pause"]
        XCTAssertTrue(pause.appears(within: 5), "no Pause button on lock screen: \(labels)")
        pause.tap()
        XCTAssertTrue(springboard.buttons["Play"].appears(within: 5), "lock screen pause did not pause")
        shot("21-lock-paused")
        springboard.buttons["Play"].tap()
        XCTAssertTrue(pause.appears(within: 5), "lock screen play did not play")

        let next = springboard.buttons["Next Track"].exists ? springboard.buttons["Next Track"] : springboard.buttons["Next"]
        XCTAssertTrue(next.exists, "no next button: \(labels)")
        next.tap()
        XCTAssertTrue(springboard.staticTexts[second].appears(within: 10), "lock screen next did not advance")
        shot("22-lock-next")
        unlock()
    }
}
