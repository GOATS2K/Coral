import XCTest

/// Playlists: make one, add and remove tracks, swipe to delete, Add to playlist.
final class PlaylistsUITests: CoralUITestCase {
    /// For a failure's message: whether the server still has the playlist's track (the tap on Remove from playlist did
    /// nothing, or the server didn't get it) or not (the app shows an old playlist).
    private func serverTracks(in playlist: String) -> String {
        let list = (try? TestLibrary.get("/api/playlists", env)) as? [[String: Any]]
        guard let count = list?.first(where: { $0["name"] as? String == playlist })?["trackCount"] as? Int else {
            return "couldn't ask the server"
        }
        return count == 0 ? "the server removed it, the app shows an old playlist" : "the server never removed it, the tap may have missed"
    }

    /// Make a playlist, add a track from an album's track menu, open it, remove the track, delete it.
    func testPlaylistFlow() throws {
        signIn()
        let albumName = try albumToPlay()
        let name = "UI test \(Int(Date().timeIntervalSince1970) % 100000)"
        let newPlaylist = app.buttons["New playlist"].firstMatch
        tapButton("Playlists")
        XCTAssertTrue(newPlaylist.appears(within: 10), "Playlists didn't open")
        shot("pl-tab")
        let field = app.textFields["Playlist name"].firstMatch
        tap(newPlaylist, opens: field, "New playlist")
        field.enter(name, in: app)
        shot("pl-new")
        tapWhenReady(app.buttons["Create"].firstMatch, "Create in New playlist")
        XCTAssertTrue(app.buttons["Add music"].firstMatch.appears(within: 10), "the new playlist didn't open")
        shot("pl-empty")

        // Add a track from an album's track menu.
        openAlbum(albumName)
        let more = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '")).firstMatch
        XCTAssertTrue(more.appears(within: 10), "no track menus on \(albumName)'s page")
        let trackTitle = String(more.label.dropFirst("More options for ".count))
        let addTo = app.buttons["Add to playlist"].firstMatch
        tap(more, opens: addTo, "the first track's menu")
        let target = app.buttons["Add to \(name)"].firstMatch
        tap(addTo, opens: target, "Add to playlist in the track menu")
        shot("pl-addto")
        tapWhenReady(target, "the new playlist in Add to playlist")
        XCTAssertTrue(target.disappears(within: 10), "Add to playlist stayed open")
        closeNotice(app.staticTexts["Added to \(name)"], "the Added to playlist notice")

        // It's in the playlist: back to the Playlists tab's root (the new playlist's page is still on its stack).
        // The row counts once it's hittable: the Playlists tab's list stays loaded behind the Search tab, so the
        // row can exist off screen and vanish while the list redraws (CI run 50676313993 failed that way).
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name + ", ")).firstMatch
        let listed = waitUntil(timeout: 20) {
            if row.exists, row.isHittable { return true }
            tapButton("Playlists")
            return row.appears(within: 3) && row.isHittable
        }
        XCTAssertTrue(listed, "the new playlist isn't listed")
        let oneTrack = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label CONTAINS '1 track'"), object: row)
        XCTAssertEqual(XCTWaiter().wait(for: [oneTrack], timeout: 10), .completed, "the playlist row says \(row.label)")
        let entry = app.buttons["More options for \(trackTitle)"].firstMatch
        tap(row, opens: entry, "the new playlist's row")
        shot("pl-page")
        let removeItem = app.buttons["Remove from playlist"].firstMatch
        tap(entry, opens: removeItem, "the track's menu on the playlist page")
        tapLastMenuItem(removeItem, "Remove from playlist in the track menu")
        let removed = entry.disappears(within: 10)
        if !removed { shot("not-removed"); print(app.debugDescription) }
        XCTAssertTrue(removed, "removing the only track didn't empty the playlist: \(serverTracks(in: name))")
        XCTAssertTrue(app.buttons["Add music"].firstMatch.appears(within: 10), "no Add music on the empty playlist")
        shot("pl-removed")

        // Add music: search in the sheet, +, Done.
        let find = app.textFields.firstMatch
        tap(app.buttons["Add music"].firstMatch, opens: find, "Add music")
        find.enter(albumName, in: app)
        // Add music's rows: "Add <title>", then "<title>, added". The page behind has its own "Add music".
        let plus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Add ' AND label != 'Add music'")).firstMatch
        XCTAssertTrue(plus.appears(within: 20), "no results in Add music")
        let added = String(plus.label.dropFirst("Add ".count))
        tapWhenReady(plus, "the + in Add music")
        XCTAssertTrue(app.buttons["\(added), added"].firstMatch.appears(within: 10), "the + didn't turn into a tick")
        shot("pl-addmusic")
        tapWhenReady(app.buttons["Done"].firstMatch, "Done in Add music")
        XCTAssertTrue(app.buttons["More options for \(added)"].firstMatch.appears(within: 10), "Add music didn't add the track")
        shot("pl-added")

        // Delete it: the page's menu, then the sheet's Delete playlist.
        tapWhenReady(app.buttons["More options"].firstMatch, "the playlist page's menu")
        tapWhenReady(app.buttons["Delete playlist"].firstMatch, "Delete playlist in the menu")
        let confirm = app.buttons["sheet-action"]
        XCTAssertTrue(confirm.appears(within: 5), "no delete sheet")
        shot("pl-delete-sheet")
        tapWhenReady(confirm, "Delete in the delete sheet")
        XCTAssertTrue(app.buttons["Add music"].firstMatch.disappears(within: 10), "the deleted playlist's page stayed open")
        XCTAssertTrue(row.disappears(within: 10), "the playlist is still listed")
        shot("pl-deleted")
    }

    /// No Edit on the Playlists tab; swipe a playlist left for Delete (asks first). The queue scrolled
    /// shows the compact bar with an inline "Queue".
    func testPlaylistSwipeAndQueueBar() throws {
        signIn()
        let name = "UI swipe \(Int(Date().timeIntervalSince1970) % 100000)"
        tapButton("Playlists")
        XCTAssertTrue(app.buttons["New playlist"].firstMatch.appears(within: 10), "Playlists didn't open")
        XCTAssertFalse(app.buttons["Edit playlists"].exists, "Edit mode is gone")
        app.buttons["New playlist"].firstMatch.tap()
        let field = app.textFields["Playlist name"].firstMatch
        XCTAssertTrue(field.appears(within: 5))
        shot("playlists-new-empty")
        field.typeText(name)
        app.buttons["Create"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Add music"].firstMatch.appears(within: 10))
        // Back to the tab's root.
        tapButton("Playlists")
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name)).firstMatch
        XCTAssertTrue(row.appears(within: 10))
        XCTAssertTrue(app.buttons["Add music"].firstMatch.disappears(within: 10), "the playlist page stayed open")
        settle()
        row.swipeLeft()
        settledShot("playlists-swipe")
        // The red block is hidden from accessibility (VoiceOver gets a Delete action), so tap where it is.
        let y = row.frame.midY, w = app.frame.width
        app.coordinate(withNormalizedOffset: .zero).withOffset(CGVector(dx: w - 40, dy: y)).tap()
        XCTAssertTrue(app.buttons["Delete playlist"].firstMatch.appears(within: 3), "Delete didn't ask first")
        app.buttons["Delete playlist"].firstMatch.tap()
        XCTAssertTrue(row.disappears(within: 10), "the playlist is still listed")

        // The queue, scrolled.
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Pause \(albumName)"].firstMatch.appears(within: 10), "the album didn't start")
        openNowPlaying()
        tapWhenReady(app.buttons["See all of the queue"].firstMatch, "See all of the queue")
        XCTAssertTrue(app.buttons["Back to now playing"].appears(within: 5), "the queue didn't open")
        settle()
        app.swipeUp(); app.swipeUp()
        XCTAssertTrue(app.staticTexts["Queue"].appears(within: 5))
        settledShot("queue-scrolled")
        XCTAssertTrue(app.buttons["Back to now playing"].isHittable)
        app.buttons["Back to now playing"].tap()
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
        XCTAssertTrue(add.appears(within: 5), "no Add to playlist in More options")
        XCTAssertFalse(app.buttons["Play next"].exists, "Play next shouldn't be in Now playing's menu")
        shot("now-playing-menu")
        add.tap()
        XCTAssertTrue(app.staticTexts["New playlist"].appears(within: 5), "the Add to playlist sheet didn't open")
        shot("now-playing-add-to-playlist")
        app.swipeDown(velocity: .fast)
        // The fixture's tracks are 20 s: pause so the menu stays on the same track while it downloads.
        if app.buttons["np-play"].label == "Pause" { app.buttons["np-play"].tap() }
        // Download: the playing track only; then Remove download.
        XCTAssertTrue(app.buttons["np-more"].appears(within: 5))
        app.buttons["np-more"].tap()
        let menuButton = { (label: String) in self.app.buttons.matching(NSPredicate(format: "label == %@", label)).firstMatch }
        if menuButton("Remove download").appears(within: 3) {
            menuButton("Remove download").tap()
            app.buttons["np-more"].tap()
        }
        XCTAssertTrue(menuButton("Download").appears(within: 5), "no Download in More options")
        menuButton("Download").tap()
        confirmDownloadIfAsked()
        // Wait until the track is on the phone: the menu then offers Remove download.
        let deadline = Date().addingTimeInterval(60)
        var downloaded = false
        while !downloaded, Date() < deadline {
            app.buttons["np-more"].tap()
            downloaded = menuButton("Remove download").appears(within: 2)
            if !downloaded { app.buttons["Close options"].firstMatch.tap(); _ = menuButton("Download").disappears(within: 2) }
        }
        XCTAssertTrue(downloaded, "the track didn't download")
        shot("now-playing-menu-downloaded")
        menuButton("Remove download").tap()
    }
}
