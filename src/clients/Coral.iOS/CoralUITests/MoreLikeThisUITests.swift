import XCTest

/// More like this on Now playing: a tapped row plays in place, Show more, Go to album, hiding a track.
final class MoreLikeThisUITests: CoralUITestCase {
    /// A tapped More like this track plays now, highlighted in place, and Up next is left as it was.
    func testMoreLikeThisTapPlaysInPlace() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let upNext = app.buttons.matching(NSPredicate(format: "label BEGINSWITH '2, '")).firstMatch
        XCTAssertTrue(upNext.appears(within: 10), "no Up next before")
        let rows = app.buttons.matching(identifier: "similar-row")
        scrollTo(rows.element(boundBy: 1), swipes: 3)
        let rec = rows.element(boundBy: Int(env["CORAL_TEST_REC_INDEX"] ?? "1") ?? 1)
        XCTAssertTrue(rec.appears(within: 10), "no More like this rows")
        let label = rec.label
        let probes = ["np-title", "np-play"].map { app.descendants(matching: .any)[$0].firstMatch }
        let upHead = app.staticTexts["Up next"].firstMatch, simHead = app.staticTexts["More like this"].firstMatch
        let y0 = (rec.frame.minY, upHead.frame.minY, simHead.frame.minY, probes.map(\.frame.height))
        settledShot("more-like-this-tap-before")
        rec.tap()
        // Taken as soon as the tap returns: the screen while the track changes.
        shot("more-like-this-tap-mid")
        let same = app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label == %@", label + ", Playing")).firstMatch
        XCTAssertTrue(same.appears(within: 10), "the tapped row isn't the one playing")
        settle()
        let after = app.buttons.matching(identifier: "similar-row").matching(NSPredicate(format: "label BEGINSWITH %@", label)).firstMatch
        print("FLIGHT-PROBE before \(y0) after \((after.frame.minY, upHead.frame.minY, simHead.frame.minY, probes.map(\.frame.height)))")
        shot("more-like-this-tap-after")
        XCTAssertTrue(same.exists && same.isSelected, "the tapped row isn't the one playing, in place")
        XCTAssertEqual(same.frame.minY, y0.0, accuracy: 0.5, "the tapped row moved")
        app.buttons["Back to the top"].firstMatch.tap()
        XCTAssertTrue(upNext.appears(within: 5), "Up next changed")
        settledShot("more-like-this-tap-top")
    }

    /// Next on an unscrolled Now playing changes the track in place (recorded for the timing).
    func testNextChangesTrackInPlace() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let title = app.descendants(matching: .any)["np-title"].firstMatch
        XCTAssertTrue(title.appears(within: 10))
        let before = title.label
        settledShot("next-in-place-before")
        app.buttons["np-next"].tap()
        // Taken as soon as the tap returns: the screen while the track changes.
        shot("next-in-place-100ms")
        XCTAssertTrue(waitForLabel(of: title, toLeave: before), "the track didn't change")
        settledShot("next-in-place-after")
        // Up next lists the tracks after the new one (task 373), or says the album ended.
        let next = app.buttons.matching(identifier: "upnext-row").firstMatch
        let lastLine = app.staticTexts["This is the last track."]
        XCTAssertTrue(waitUntil(timeout: 5) { next.exists || lastLine.exists }, "Up next lost its rows")
    }

    /// More like this shows 10, and Show more adds the next 10.
    func testMoreLikeThisShowMore() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let similar = app.buttons.matching(identifier: "similar-row")
        let more = app.buttons["Show more tracks like this"].firstMatch
        scrollTo(more, swipes: 6)
        XCTAssertTrue(similar.firstMatch.appears(within: 20), "no More like this rows")
        let rows = similar.count
        if rows < 10 {
            // A small library: 10 or fewer recommendations, so there's nothing to show more of.
            XCTAssertFalse(more.exists, "Show more with only \(rows) recommendations")
            shot("more-like-this-few")
            throw XCTSkip("only \(rows) recommendations in this library")
        }
        XCTAssertTrue(more.appears(within: 5), "no Show more")
        XCTAssertEqual(similar.count, 10)
        settledShot("more-like-this-ten")
        more.tap()
        // The next 10, or what's left; with nothing left the pill goes.
        XCTAssertTrue(waitUntil(timeout: 10) { similar.count > 10 }, "Show more added nothing")
        let shown = similar.count
        if shown < 20 { XCTAssertTrue(more.disappears(within: 5), "Show more with nothing left") }
        settledShot("more-like-this-twenty")
        app.swipeUp(); settledShot("more-like-this-pill")
    }

    /// Go to <album> in a More like this track's menu closes the player and opens the album.
    func testGoToAlbumFromPlayer() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        // Not on the album's own page.
        tapWhenReady(trackMenus.element(boundBy: 0), "the first track's menu")
        let playNext = app.buttons["Play next"].firstMatch
        XCTAssertTrue(playNext.appears(within: 3))
        XCTAssertFalse(app.buttons["Go to album"].exists, "Go to album on the album's own page")
        settledShot("go-to-album-own-menu")
        playNext.tap()
        XCTAssertTrue(playNext.disappears(within: 5), "the menu stayed open")
        closeNotice(app.staticTexts["Playing next"], "the Playing next notice")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let rows = app.buttons.matching(identifier: "similar-row")
        scrollTo(rows.element(boundBy: 0), swipes: 3)
        XCTAssertTrue(rows.firstMatch.appears(within: 20), "no More like this rows")
        let title = rows.element(boundBy: 0).label.components(separatedBy: ", ").first ?? ""
        app.buttons["More options for \(title)"].firstMatch.tap()
        // Plain "Go to album" / "Go to artist" here.
        let go = app.buttons["Go to album"].firstMatch
        XCTAssertTrue(go.appears(within: 3), "no Go to album in the menu")
        XCTAssertTrue(app.buttons["Go to artist"].exists, "no Go to artist in the menu")
        settledShot("go-to-album-menu")
        go.tap()
        XCTAssertTrue(app.buttons["np-play"].disappears(within: 10), "the player didn't close")
        XCTAssertTrue(pagePlay.appears(within: 10), "the album page didn't open")
        settledShot("go-to-album-opened")
    }

    /// Hiding a track from recommendations (task 119): hide a track from a track menu, the notice and Undo, the Settings row and list, Recommend
    /// again, the empty list, and offline (greyed, the banner, nothing changes). Needs a debug session
    /// (CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN); CORAL_TEST_ALBUM names an album with at least two tracks.
    func testHideFromRecommendations() throws {
        let albumName = try albumToPlay()
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        func openAlbum() {
            searchHit(albumName, prefix: albumName).tap()
            XCTAssertTrue(menus.firstMatch.appears(within: 10), "the album page didn't open")
        }
        func item(_ label: String) -> XCUIElement { app.buttons[label].firstMatch }
        func openSettings() {
            // Account is on Home's top level: Home, and Home again pops to it.
            let account = app.buttons["Account"].firstMatch
            if !account.exists { tapButton("Home"); _ = account.appears(within: 5) }
            if !account.isHittable { tapButton("Home"); _ = waitUntil(timeout: 5) { account.isHittable } }
            tapButton("Account", timeout: 20)
            XCTAssertTrue(app.buttons["Done"].firstMatch.appears(within: 5))
        }
        let hide = "Don’t recommend this track", again = "Recommend this track again", row = "Hidden from recommendations"

        try debugLaunch(offline: false)
        openAlbum()
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(hide).appears(within: 5), "no Don't recommend in the track menu")
        shot("hidden-tracks-menu")
        item(hide).tap()
        let hidden = app.staticTexts[row]
        XCTAssertTrue(hidden.appears(within: 5), "no Hidden from recommendations notice")
        shot("hidden-tracks-notice")
        closeNotice(hidden, "the Hidden from recommendations notice")
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).appears(within: 5), "the menu didn't flip to Recommend this track again")
        shot("hidden-tracks-menu-again")
        item(again).tap()
        XCTAssertTrue(app.staticTexts["Recommended again"].appears(within: 5), "no Recommended again notice")
        app.buttons["Undo"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Recommended again"].disappears(within: 5), "the notice stayed after Undo")
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).appears(within: 5), "Undo didn't hide it again")
        // Close the menu by tapping above it, on the album art.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.15)).tap()
        XCTAssertTrue(item(again).disappears(within: 5), "the menu stayed open")
        menus.element(boundBy: 1).tap()
        tapWhenReady(item(hide), "Don't recommend in the second track's menu")
        XCTAssertTrue(item(hide).disappears(within: 5), "the menu stayed open")
        closeNotice(hidden, "the second Hidden from recommendations notice")

        openSettings()
        let settingsRow = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", row)).firstMatch
        XCTAssertTrue(settingsRow.appears(within: 5), "no Hidden from recommendations row")
        XCTAssertTrue(waitUntil(timeout: 5) { settingsRow.label.contains("2") }, "the row doesn't count 2: \(settingsRow.label)")
        settledShot("hidden-tracks-settings")
        settingsRow.tap()
        let pills = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Recommend ' AND label ENDSWITH ' again'"))
        XCTAssertTrue(pills.firstMatch.appears(within: 10), "the list didn't load")
        XCTAssertEqual(pills.count, 2)
        shot("hidden-tracks-list")

        // Offline: the list as loaded, pills greyed; a tap says why and nothing changes. The album is downloaded
        // first, as offline Search lists only downloaded music.
        try downloadAlbums([albumName])
        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.appears(within: 20), "not offline")
        openAlbum()
        menus.element(boundBy: 0).tap()
        XCTAssertTrue(item(again).appears(within: 5))
        shot("hidden-tracks-menu-offline")
        item(again).tap()
        XCTAssertTrue(app.staticTexts["You’re offline"].appears(within: 3), "no offline banner")
        shot("hidden-tracks-offline-notice")
        closeNotice(app.staticTexts["You’re offline"], "the offline banner")
        openSettings()
        XCTAssertTrue(settingsRow.appears(within: 5))
        shot("hidden-tracks-settings-offline")
        settingsRow.tap()
        XCTAssertTrue(app.staticTexts["You’re offline"].appears(within: 3), "no offline banner in Settings")
        shot("hidden-tracks-settings-offline-notice")

        // Back online: recommend both again; the list ends empty.
        try debugLaunch(offline: false)
        openSettings()
        XCTAssertTrue(settingsRow.appears(within: 5))
        settingsRow.tap()
        XCTAssertTrue(pills.firstMatch.appears(within: 10))
        shot("hidden-tracks-list-online")
        pills.firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Recommended again"].appears(within: 5), "no Recommended again notice in the list")
        XCTAssertTrue(waitUntil(timeout: 5) { pills.count == 1 }, "Recommend again didn't take the row away")
        settledShot("hidden-tracks-recommended-again")
        pills.firstMatch.tap()
        let empty = app.staticTexts["To hide a track, open its menu and choose “Don’t recommend this track”."]
        XCTAssertTrue(empty.appears(within: 5), "no empty lede")
        shot("hidden-tracks-empty")
    }
}
