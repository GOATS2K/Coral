import XCTest

/// The Tracks page: Shuffle, Find in tracks and an empty library.
final class TracksUITests: CoralUITestCase {
    private var count: XCUIElement { app.staticTexts.matching(NSPredicate(format: "label MATCHES %@", "^[0-9.,]+ tracks?$")).firstMatch }
    private var shuffle: XCUIElement { app.buttons["Shuffle all tracks"].firstMatch }

    private func openTracks() {
        openLibrary("Tracks")
        XCTAssertTrue(app.textFields["Find in tracks"].firstMatch.appears(within: 20), "Tracks didn't open")
    }

    /// The playing title, then Up next's rows ("title, artist"). Closes Now playing again.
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
        let field = app.textFields["Find in tracks"].firstMatch
        field.enter(album, in: app)
        let found = matches.count == 1 ? "1 track" : "\(matches.count) tracks"
        XCTAssertTrue(app.staticTexts[found].firstMatch.appears(within: 15), "Find didn't show \(found) for \(album)")
        // The keyboard covers the mini player.
        field.typeText("\n")
        XCTAssertTrue(app.keyboards.firstMatch.disappears(within: 5), "the keyboard stayed")
        tapWhenReady(shuffle, "Shuffle")
        let played = queue()
        XCTAssertTrue(played.allSatisfy { row in matches.contains { row == $0 || row.hasPrefix($0 + ", ") } }, "\(played) has a track that doesn't match \(album)")
    }

    /// Start from a track, turn its own key off, and back to all tracks.
    func testStartFromATrack() throws {
        signIn()
        let track = try TestLibrary.trackToMix(env)
        openTracks()
        XCTAssertTrue(count.appears(within: 20), "no track count")
        let start = app.buttons["Start from a track"].firstMatch
        guard start.appears(within: 10) else { throw XCTSkip("This server can't filter tracks.") }
        let all = count.label
        tapWhenReady(start, "Start from a track")
        app.textFields["Find a track"].firstMatch.enter(track.title, in: app)
        let row = app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ AND label CONTAINS 'BPM'", track.title)).firstMatch
        tapWhenReady(row, "\(track.title) in the matches")

        let close = app.buttons["Show all tracks"].firstMatch
        XCTAssertTrue(close.appears(within: 10), "no card for \(track.title)")
        XCTAssertTrue(waitForLabel(of: count, toLeave: all), "the list has every track")
        let mixing = count.label
        XCTAssertNotEqual(mixing, "0 tracks")
        tapWhenReady(app.buttons.matching(NSPredicate(format: "label CONTAINS '5 keys'")).firstMatch, "The card's keys and BPM")
        settle()
        tapWhenReady(app.buttons["\(track.key), Same key"].firstMatch, "The track's own key")
        tapWhenReady(app.buttons["Done"].firstMatch, "Done")
        XCTAssertTrue(waitForLabel(of: count, toLeave: mixing), "the list still has the tracks in \(track.key)")

        tapWhenReady(close, "Show all tracks")
        XCTAssertTrue(waitUntil { self.count.label == all }, "not every track is back")
        XCTAssertTrue(start.exists, "the filters didn't come back")
    }

    /// Offline the page lists the downloaded tracks, and Shuffle plays them.
    func testOfflineShufflePlaysTheDownloadedTracks() throws {
        signIn()
        let album = try albumToPlay()
        let tracks = try TestLibrary.album(env).tracks.map(\.title)
        try downloadAlbums([album])
        try debugLaunch(offline: true)
        XCTAssertTrue(app.buttons["Offline"].firstMatch.appears(within: 20), "no Offline pill")
        openTracks()
        XCTAssertTrue(app.staticTexts["\(tracks.count) tracks"].firstMatch.appears(within: 15), "not the album's \(tracks.count) tracks")
        settledShot("tracks-offline")
        tapWhenReady(shuffle, "Shuffle")
        let played = queue()
        XCTAssertTrue(played.allSatisfy { row in tracks.contains { row == $0 || row.hasPrefix($0 + ", ") } }, "\(played) isn't from \(album)")
    }

    /// A server with no music: CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN.
    func testAnEmptyLibrarySaysNoTracks() throws {
        guard let server = env["CORAL_TEST_EMPTY_SERVER"], let token = env["CORAL_TEST_EMPTY_TOKEN"] else {
            throw XCTSkip("Needs a server with no music: CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN.")
        }
        app.terminate()
        // An empty Library has no tiles: the tab opens on Tracks when it was left there.
        app.launchArguments = ["-libraryPage", "tracks"]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        XCTAssertTrue(app.buttons["Account"].firstMatch.appears(within: 20), "not signed in")
        tapButton("Library")
        XCTAssertTrue(app.staticTexts["No tracks"].firstMatch.appears(within: 15), "no \"No tracks\" line")
        XCTAssertFalse(app.staticTexts["0 tracks"].exists)
        XCTAssertFalse(shuffle.exists, "Shuffle shows with nothing to play")
        XCTAssertFalse(app.buttons["Play all tracks"].exists, "Play shows with nothing to play")
        settledShot("tracks-empty")
    }
}
