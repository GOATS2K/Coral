import XCTest

/// The Tracks page: Shuffle, a row, Find in tracks and an empty library.
final class TracksUITests: CoralUITestCase {
    private var count: XCUIElement { app.staticTexts.matching(NSPredicate(format: "label MATCHES %@", "^[0-9.,]+ tracks?$")).firstMatch }
    private var shuffle: XCUIElement { app.buttons["Shuffle all tracks"].firstMatch }

    private func openTracks() {
        tapButton("Playlists")
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Tracks'")).firstMatch
        tap(row, opens: app.textFields["Find in tracks"].firstMatch, timeout: 20, "Tracks on the Playlists tab")
    }

    /// The titles in Up next, with the playing one first. Closes Now playing again.
    private func queue() -> [String] {
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch
        XCTAssertTrue(title.appears(within: 10), "Now playing didn't open")
        let rows = app.buttons.matching(identifier: "upnext-row")
        XCTAssertTrue(rows.firstMatch.appears(within: 10), "Up next is empty")
        let titles = [title.label] + rows.allElementsBoundByIndex.prefix(8).map(\.label)
        tapWhenReady(app.buttons["Close player"].firstMatch, "Close in Now playing")
        XCTAssertTrue(title.disappears(within: 10), "Now playing stayed open")
        return titles
    }

    func testShuffleTwicePlaysTwoQueues() throws {
        signIn()
        openTracks()
        XCTAssertTrue(count.appears(within: 20), "no track count")
        let tracks = Int(count.label.filter(\.isNumber)) ?? 0
        try XCTSkipIf(tracks < 20, "Needs 20 tracks: a small library can come in the same order twice.")
        settledShot("tracks-page")
        tapWhenReady(shuffle, "Shuffle")
        let first = queue()
        tapWhenReady(shuffle, "Shuffle again")
        let second = queue()
        XCTAssertNotEqual(first, second, "Shuffle played the same queue twice")
        shot("tracks-shuffled")
    }

    func testFindThenShufflePlaysOnlyMatches() throws {
        signIn()
        let album = try albumToPlay()
        let matches = try TestLibrary.trackTitles(with: album, env)
        openTracks()
        XCTAssertTrue(count.appears(within: 20), "no track count")
        app.textFields["Find in tracks"].firstMatch.enter(album, in: app)
        let found = matches.count == 1 ? "1 track" : "\(matches.count) tracks"
        XCTAssertTrue(app.staticTexts[found].firstMatch.appears(within: 15), "Find didn't show \(found) for \(album)")
        tapWhenReady(shuffle, "Shuffle")
        let played = queue()
        XCTAssertTrue(played.allSatisfy(matches.contains), "\(played) has a track that doesn't match \(album)")
    }

    func testARowPlaysAndTheNextRowFollows() {
        signIn()
        openTracks()
        XCTAssertTrue(trackMenus.element(boundBy: 2).appears(within: 20), "no track rows")
        let titles = (1...2).map { String(trackMenus.element(boundBy: $0).label.dropFirst("More options for ".count)) }
        tapWhenReady(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", titles[0] + ",")).firstMatch, "the second row")
        XCTAssertEqual(Array(queue().prefix(2)), titles, "the row and the one under it")
    }

    /// A server with no music: CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN.
    func testAnEmptyLibrarySaysNoTracks() throws {
        guard let server = env["CORAL_TEST_EMPTY_SERVER"], let token = env["CORAL_TEST_EMPTY_TOKEN"] else {
            throw XCTSkip("Needs a server with no music: CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN.")
        }
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        XCTAssertTrue(app.buttons["Account"].firstMatch.appears(within: 20), "not signed in")
        openTracks()
        XCTAssertTrue(app.staticTexts["No tracks"].firstMatch.appears(within: 15), "no \"No tracks\" line")
        XCTAssertFalse(app.staticTexts["0 tracks"].exists)
        XCTAssertFalse(shuffle.exists, "Shuffle shows with nothing to play")
        XCTAssertFalse(app.buttons["Play all tracks"].exists, "Play shows with nothing to play")
        settledShot("tracks-empty")
    }
}
