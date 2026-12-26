import XCTest

/// The Library tab: the overview, a label, and where the tab opens.
final class LibraryTabUITests: CoralUITestCase {
    private var labels: XCUIElement { app.buttons["library-labels"].firstMatch }
    private func button(_ prefix: String) -> XCUIElement { app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch }
    private func back(to page: String) -> XCUIElement { app.buttons["Back to \(page)"].firstMatch }

    /// Skips on a library with no labels (CI's tone albums).
    private func openLabels() throws {
        tapButton("Library")
        XCTAssertTrue(app.buttons["library-albums"].firstMatch.appears(within: 20), "Library didn't open")
        try XCTSkipUnless(labels.appears(within: 5), "Needs an album with a label.")
        settledShot("library")
        tapWhenReady(labels, "See all labels")
        XCTAssertTrue(app.textFields.firstMatch.appears(within: 10), "Labels didn't open")
        settledShot("library-labels")
    }

    func testALabelPlaysAndItsButtonPauses() throws {
        signIn()
        try openLabels()
        let row = app.buttons.matching(NSPredicate(format: "label MATCHES %@", "^.*, [0-9]+ albums?$")).firstMatch
        XCTAssertTrue(row.appears(within: 10), "no label row")
        let name = String(row.label.prefix(upTo: row.label.range(of: ", ", options: .backwards)!.lowerBound))
        tapWhenReady(row, name)
        tapWhenReady(app.buttons["Play \(name)"].firstMatch, "Play")
        XCTAssertTrue(app.buttons["Pause \(name)"].firstMatch.appears(within: 20), "Play didn't turn into Pause")
        settledShot("library-label-playing")
        tapWhenReady(app.buttons["Pause \(name)"].firstMatch, "Pause")
        XCTAssertTrue(app.buttons["Play \(name)"].firstMatch.appears(within: 10), "Pause didn't turn into Play")
        // Now playing's title leads back to the label.
        tapButton("Home")
        openNowPlaying()
        tapWhenReady(app.buttons.matching(NSPredicate(format: "label CONTAINS %@", name)).firstMatch, "Now playing's title")
        XCTAssertTrue(app.buttons["Shuffle \(name)"].firstMatch.appears(within: 10), "the title doesn't open the label")
    }

    func testFindInLabels() throws {
        signIn()
        try openLabels()
        app.textFields.firstMatch.enter("zzqx", in: app)
        XCTAssertTrue(app.staticTexts["No label matches “zzqx”."].firstMatch.appears(within: 10), "Find doesn't say it found nothing")
    }

    /// Skips on a library with no mixes.
    private func openMixes() throws {
        tapButton("Library")
        let tile = app.buttons["library-mixes"].firstMatch
        try XCTSkipUnless(tile.appears(within: 10) && tile.label != "Mixes, 0", "Needs a track of 30 minutes.")
        settledShot("library-tiles")
        tapWhenReady(tile, "Mixes")
        XCTAssertTrue(trackMenus.firstMatch.appears(within: 10), "no mixes")
    }

    /// Takes an album's mixes off and brings them back, then the same from Search.
    func testMixesAreRemovedAndAddedBack() throws {
        signIn()
        try openMixes()
        settledShot("library-mixes")
        let count = trackMenus.count, menu = trackMenus.firstMatch
        let title = String(menu.label.dropFirst("More options for ".count))
        func choose(_ item: String) { tapWhenReady(app.buttons["More options for \(title)"].firstMatch, "the menu"); tapLastMenuItem(app.buttons[item].firstMatch, item) }
        let undo = app.buttons["Undo"].firstMatch, removed = app.staticTexts["Removed from Mixes"].firstMatch
        // The menu fits here, and a swipe would close it.
        tapWhenReady(menu, "the menu")
        tapWhenReady(app.buttons["Remove from Mixes"].firstMatch, "Remove from Mixes")
        XCTAssertTrue(removed.appears(within: 10), "no notice")
        settledShot("library-mixes-removed")
        XCTAssertEqual(trackMenus.count, count - 1)
        let more = button("Remove ")
        if more.exists {
            tapWhenReady(more, "Remove more")
            XCTAssertTrue(removed.disappears(within: 10), "the others stayed")
            settledShot("library-mixes-removed-more")
        }
        tapWhenReady(undo, "Undo")
        XCTAssertTrue(waitUntil { trackMenus.count == count }, "Undo didn't bring all back")

        openTrackMenu(title)
        tapLastMenuItem(app.buttons["Remove from Mixes"].firstMatch, "Remove from Mixes")
        XCTAssertTrue(removed.appears(within: 10), "no notice in Search")
        choose("Add to Mixes")
        XCTAssertTrue(app.staticTexts["Added to Mixes"].firstMatch.appears(within: 10), "adding back says nothing")
        XCTAssertFalse(removed.exists, "the older notice covers the new one")
        settledShot("library-mixes-added")
        // The other way round.
        choose("Remove from Mixes")
        XCTAssertTrue(removed.appears(within: 10))
        tapWhenReady(app.buttons["More options for \(title)"].firstMatch, "the menu")
        tapWhenReady(app.buttons["Add to queue"].firstMatch, "Add to queue")
        XCTAssertTrue(app.staticTexts["Added to queue"].firstMatch.appears(within: 10))
        XCTAssertTrue(removed.disappears(within: 5), "Removed from Mixes covers Added to queue")
        choose("Add to Mixes")
        XCTAssertTrue(app.staticTexts["Added to Mixes"].firstMatch.appears(within: 10))

        try debugLaunch(offline: false)
        waitForHub()
        tapButton("Library")
        XCTAssertTrue(back(to: "Library").appears(within: 10), "a new start forgot Mixes")
        XCTAssertTrue(app.staticTexts["Mixes"].firstMatch.exists)
        XCTAssertEqual(trackMenus.count, count)
    }

    /// Offline, a mix that isn't on the phone still opens its menu, and Remove says why it can't.
    func testAGreyedMixOpensItsMenuOffline() throws {
        signIn()
        try openMixes()
        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.appears(within: 20), "not offline")
        tapButton("Library")
        tapWhenReady(trackMenus.firstMatch, "a greyed mix's menu")
        XCTAssertTrue(app.buttons["Track details"].firstMatch.appears(within: 5), "the menu didn't open")
        let offline = app.staticTexts["You can change Mixes when you’re back online."].firstMatch
        XCTAssertFalse(offline.exists, "the tap reached the hidden Remove")
        tapWhenReady(app.buttons["Remove from Mixes"].firstMatch, "Remove from Mixes")
        XCTAssertTrue(offline.appears(within: 5), "Remove offline says nothing")
    }

    func testTheTabOpensWhereItWasLeft() throws {
        signIn()
        openLibrary("Artists")
        tapButton("Home")
        tapButton("Library")
        XCTAssertTrue(back(to: "Library").appears(within: 10), "another tab in between closed Artists")
        // A second tap goes to the overview, and Years opens from it.
        tapButton("Library")
        let years = app.buttons["library-row-years"].firstMatch
        XCTAssertTrue(app.buttons["library-albums"].firstMatch.appears(within: 10), "a second tap doesn't go to the overview")
        XCTAssertTrue(scrollTo(years), "no Years row")
        tapWhenReady(years, "Years")
        XCTAssertTrue(app.staticTexts["Years"].firstMatch.appears(within: 10), "Years didn't open")
        settledShot("library-years")
        try debugLaunch(offline: false)
        waitForHub()
        tapButton("Library")
        XCTAssertTrue(back(to: "Library").appears(within: 10), "a new start forgot the page")
        XCTAssertTrue(app.staticTexts["Years"].firstMatch.exists)
        // Offline the overview comes from the saved lists.
        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.appears(within: 20), "no Offline pill")
        tapButton("Library")
        tapWhenReady(back(to: "Library"), "back")
        XCTAssertTrue(app.buttons["library-albums"].firstMatch.appears(within: 10), "no overview offline")
        settledShot("library-offline")
        // Nothing is downloaded: Show all albums turns off Albums' Downloaded only, which is on offline.
        let downloads = app.buttons["library-row-downloads"].firstMatch
        XCTAssertTrue(scrollTo(downloads), "no Downloads row")
        tapWhenReady(downloads, "Downloads")
        tapWhenReady(app.buttons["Show all albums"].firstMatch, "Show all albums")
        let sort = app.buttons["sort-albums"].firstMatch
        XCTAssertTrue(sort.appears(within: 10), "Albums didn't open")
        XCTAssertFalse(sort.label.hasSuffix("Showing downloaded only"), "Albums still shows downloaded only")
        XCTAssertTrue(app.staticTexts["Nothing downloaded yet"].firstMatch.disappears(within: 5), "Albums is empty")
    }
}
