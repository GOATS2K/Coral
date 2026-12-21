import XCTest

/// Downloads: an album, a track, Downloaded only, and the download Live Activity.
final class DownloadsUITests: CoralUITestCase {
    /// Download an album from its page (asking for the quality), then see it in Settings → Downloads.
    func testDownloadAlbum() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        let circle = app.buttons["Download \(albumName)"].firstMatch
        XCTAssertTrue(circle.appears(within: 10), "no download circle on the album page")
        shot("dl-album")
        // On CI the album page can still be settling when the circle exists: XCTest then computes no hit point
        // ({-1, -1}) and the tap lands nowhere. Wait until the circle takes taps, and tap again while no sheet came
        // and the circle still says Download.
        let confirm = app.buttons["download-confirm"]
        for _ in 0..<3 where !confirm.exists {
            // A slow sheet from the tap before counts too.
            XCTAssertTrue(waitUntil(timeout: 10) { confirm.exists || circle.isHittable }, "the download circle never took taps")
            if confirm.exists { break }
            circle.tap()
            if confirm.appears(within: 5) { break }
            print("no quality sheet after tapping the download circle, tapping again")
        }
        XCTAssertTrue(confirm.appears(within: 5), "no quality sheet after the download circle")
        shot("dl-sheet")
        confirm.tap()
        // Downloading: the circle's label changes from "Download …" once the sheet is gone.
        XCTAssertTrue(confirm.disappears(within: 10), "the quality sheet stayed open")
        shot("dl-downloading")
        let done = app.buttons["Downloaded. Remove \(albumName) from this iPhone"]
        if !done.appears(within: 120) { shot("dl-not-done"); print(app.debugDescription) }
        XCTAssertTrue(done.exists, "album did not finish downloading")
        shot("dl-done")
        // Settings → Downloads lists it.
        // The album page's bar: "Back to <previous page>".
        tapBack()
        tapWhenReady(app.buttons["Account"].firstMatch, "Account button on the hub")
        tapWhenReady(app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Downloads")).firstMatch, "Downloads in Settings")
        XCTAssertTrue(app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS %@", albumName)).firstMatch.appears(within: 10),
                      "\(albumName) isn't in Settings → Downloads")
        shot("dl-page")
    }

    /// After Download from a track's ···, the menu offers Remove download,
    /// also after leaving and re-entering the album; Remove download brings Download back.
    func testRemoveDownload() throws {
        signIn()
        let albumName = try albumToPlay()
        let menu = trackMenus.element(boundBy: 1)
        func openTheAlbum() {
            openAlbum(albumName)
            XCTAssertTrue(menu.appears(within: 10), "no track menus on the album page")
        }
        let remove = app.buttons["Remove download"], download = app.buttons["Download"].firstMatch
        openTheAlbum()
        menu.tap()
        XCTAssertNotNil(waitForEither(remove, download, timeout: 5), "the track menu didn't open")
        if remove.exists {
            remove.tap()
            XCTAssertTrue(remove.disappears(within: 5), "the menu stayed open")
            menu.tap()
        }
        tapWhenReady(download, "Download in the track menu")
        // New downloads = Ask: the quality sheet.
        if app.buttons["download-confirm"].appears(within: 3) { app.buttons["download-confirm"].tap() }
        XCTAssertTrue(waitForTrackDownloaded(menu), "the track didn't finish downloading")
        menu.tap()
        XCTAssertTrue(remove.appears(within: 3), "no Remove download on the same page")
        settledShot("rd-menu-after")
        remove.tap()
        XCTAssertTrue(remove.disappears(within: 5), "the menu stayed open")
        menu.tap()
        XCTAssertTrue(app.buttons["Download"].appears(within: 3), "Download didn't come back")
        download.tap()
        if app.buttons["download-confirm"].appears(within: 3) { app.buttons["download-confirm"].tap() }
        XCTAssertTrue(waitForTrackDownloaded(menu), "the track didn't finish downloading again")
        // Come back to it fresh: relaunch (the download is on disk and in the index).
        app.terminate(); app.launchArguments = []; app.launch()
        XCTAssertTrue(app.staticTexts["Recently added"].appears(within: 20), "library did not load after relaunch")
        openTheAlbum()
        menu.tap()
        XCTAssertTrue(remove.appears(within: 3), "no Remove download after re-entering")
        remove.tap()
        XCTAssertTrue(remove.disappears(within: 5), "the menu stayed open")
    }

    /// "Downloaded only" on Albums, Artists, Playlists and Search. Waits for each state; no sleeps.
    func testDownloadedOnlyFilter() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        // One track on the phone, so every filter has something to keep.
        let menus = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'More options for '"))
        XCTAssertTrue(menus.element(boundBy: 1).appears(within: 10))
        menus.element(boundBy: 1).tap()
        if app.buttons["Download"].appears(within: 3) {
            app.buttons["Download"].firstMatch.tap()
            if app.buttons["download-confirm"].appears(within: 3) { app.buttons["download-confirm"].tap() }
            // Done when the track's menu offers Remove download.
            XCTAssertTrue(waitForTrackDownloaded(menus.element(boundBy: 1)), "the track didn't finish downloading")
        } else {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.1)).tap()
        }

        // Relaunch signed in (setUp's -uitest-reset would sign out), so the library tabs read the new download.
        app.terminate(); app.launchArguments = []; app.launch()
        XCTAssertTrue(app.buttons["Albums"].firstMatch.appears(within: 20), "no tab bar after relaunch")
        func sortButton(_ tab: String) -> XCUIElement { app.buttons["sort-" + tab.lowercased()].firstMatch }
        func filterOn(_ tab: String, shotName: String) {
            tapButton(tab)
            let sort = sortButton(tab)
            XCTAssertTrue(sort.appears(within: 10), "\(tab) didn't open")
            XCTAssertFalse(sort.label.hasSuffix("Showing downloaded only"), "\(tab) starts filtered")
            sort.tap()
            XCTAssertTrue(app.buttons["Downloaded only"].appears(within: 5), "no Downloaded only in \(tab)'s menu")
            shot(shotName + "-menu")
            app.buttons["Downloaded only"].tap()
            let on = XCTNSPredicateExpectation(predicate: NSPredicate(format: "label ENDSWITH 'Showing downloaded only'"), object: sort)
            // 15 s: on a busy CI runner one look at the button took 8 s, so a 5 s wait ended before its first answer.
            XCTAssertEqual(XCTWaiter().wait(for: [on], timeout: 15), .completed, "\(tab)'s sort button doesn't say it's filtered")
            shot(shotName)
        }
        filterOn("Albums", shotName: "downloaded-only-albums")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", albumName + ",")).firstMatch.appears(within: 5), "the downloaded album isn't kept")
        filterOn("Artists", shotName: "downloaded-only-artists")
        filterOn("Playlists", shotName: "downloaded-only-playlists")
        XCTAssertFalse(app.staticTexts["Your playlists"].exists, "Downloaded only still shows the library rows")
        XCTAssertTrue(app.buttons["New playlist"].firstMatch.exists, "New playlist is gone")

        _ = searchAlbum(albumName)
        let toggle = app.buttons["Downloaded only"].firstMatch
        XCTAssertTrue(toggle.appears(within: 10), "no Downloaded only toggle in search")
        toggle.tap()
        XCTAssertTrue(toggle.isSelected, "the search toggle doesn't read as on")
        shot("downloaded-only-search")

        // Every test's launch (-uitest-reset) clears the filters, so nothing to undo here.
    }

    /// Screenshots: the download Live Activity in a fixed state (-uitest-live-demo, or
    /// CORAL_TEST_LIVE_WAITING for the waiting state), on the Home Screen's Dynamic Island and the Lock Screen.
    func testLiveActivityShots() throws {
        let waiting = env["CORAL_TEST_LIVE_WAITING"] == "1"
        let tag = waiting ? "live-waiting" : "live"
        app.terminate()
        app.launchArguments = [waiting ? "-uitest-live-waiting" : "-uitest-live-demo"]
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
        XCUIDevice.shared.press(.home)
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        XCTAssertTrue(springboard.wait(for: .runningForeground, timeout: 10))
        let compact = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral download'")).firstMatch
        XCTAssertTrue(compact.appears(within: 15), "no compact Island")
        wait(for: [expectation(for: NSPredicate(format: "hittable == true"), evaluatedWith: compact)], timeout: 10)
        shot("\(tag)-island")
        // Long-press the Island (top centre) to expand it.
        springboard.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.035)).press(forDuration: 1.2)
        _ = springboard.buttons["Stop downloads"].appears(within: 5)
        shot("\(tag)-island-expanded")
        XCUIDevice.shared.press(.home)
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        XCUIDevice.shared.perform(NSSelectorFromString("pressLockButton"))
        let card = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral is downloading' OR label BEGINSWITH 'Coral download of'")).firstMatch
        _ = card.appears(within: 10)
        for b in ["Allow", "Always Allow"] where springboard.buttons[b].exists { springboard.buttons[b].tap() }
        _ = card.appears(within: 5)
        shot("\(tag)-lock")
    }

    /// The width in pixels of the black Island across the screen's centre, on the row through its middle.
    private func islandWidth(_ image: UIImage) -> Int {
        guard let cg = image.cgImage, let data = cg.dataProvider?.data, let p = CFDataGetBytePtr(data) else { return .max }
        let y = Int(Double(cg.height) * 0.035), mid = cg.width / 2, bpp = cg.bitsPerPixel / 8
        func dark(_ x: Int) -> Bool {
            let o = y * cg.bytesPerRow + x * bpp
            return Int(p[o]) + Int(p[o + 1]) + Int(p[o + 2]) < 40
        }
        guard dark(mid) else { return 0 }
        var l = mid, r = mid
        while l > 0, dark(l - 1) { l -= 1 }
        while r < cg.width - 1, dark(r + 1) { r += 1 }
        return r - l + 1
    }

    /// Stop in the expanded Island must work while Coral is in the background, and end the activity.
    func testLiveActivityStopInBackground() throws {
        app.terminate()
        app.launchArguments = ["-uitest-live-demo"]
        app.launch()
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
        XCUIDevice.shared.press(.home)
        let springboard = XCUIApplication(bundleIdentifier: "com.apple.springboard")
        XCTAssertTrue(springboard.wait(for: .runningForeground, timeout: 10))
        let compact = springboard.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Coral download'")).firstMatch
        XCTAssertTrue(compact.appears(within: 15), "no compact Island")
        wait(for: [expectation(for: NSPredicate(format: "hittable == true"), evaluatedWith: compact)], timeout: 10)
        springboard.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.035)).press(forDuration: 1.2)
        let stop = springboard.buttons["Stop downloads"]
        XCTAssertTrue(stop.appears(within: 5), "no Stop in the expanded Island")
        stop.tap()
        // SpringBoard's accessibility tree keeps the ended activity's elements, so look at the pixels: the Island
        // with no activity is about 408 px wide at 3x; with the compact activity about 556.
        let tapped = Date(), deadline = tapped.addingTimeInterval(10)   // SpringBoard keeps the expanded view 6.5–8.3 s
        var width = Int.max
        while Date() < deadline {
            width = islandWidth(XCUIScreen.main.screenshot().image)
            if width < 480 { break }
            RunLoop.current.run(until: Date().addingTimeInterval(0.25))
        }
        print("Island collapsed after \(Date().timeIntervalSince(tapped)) s (width \(width))")
        shot("live-after-stop")
        XCTAssertLessThan(width, 480, "the Island still shows the activity 10 s after Stop")
        XCTAssertNotEqual(app.state, .runningForeground, "Stop opened Coral")
    }
}
