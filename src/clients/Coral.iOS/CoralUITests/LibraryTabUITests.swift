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
