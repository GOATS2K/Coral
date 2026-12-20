import XCTest

/// Task 373 on a real server: Now playing's Up next lists only the tracks after the playing one. On the last track
/// it says "This is the last track." with repeat off, and is empty with Repeat All or Repeat One.
/// Needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and CORAL_UPNEXT_ALBUM (an album id, a short album is quickest).
/// Skips without them. CORAL_TEST_SHOTS saves screenshots.
final class UpNextUITests: XCTestCase {
    private let lastLine = "This is the last track."

    /// The album's track titles in album order (disc, then track number), as the app plays them.
    private func titles(server: String, token: String, album: String) throws -> [String] {
        var req = URLRequest(url: URL(string: server + "/api/albums/" + album)!)
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        var out: Data?
        let done = expectation(description: "album")
        URLSession.shared.dataTask(with: req) { d, _, _ in out = d; done.fulfill() }.resume()
        wait(for: [done], timeout: 10)
        let json = try XCTUnwrap(try JSONSerialization.jsonObject(with: XCTUnwrap(out)) as? [String: Any])
        let tracks = try XCTUnwrap(json["tracks"] as? [[String: Any]])
        return tracks.sorted {
            let a = ($0["discNumber"] as? Int ?? 0, $0["trackNumber"] as? Int ?? 0)
            let b = ($1["discNumber"] as? Int ?? 0, $1["trackNumber"] as? Int ?? 0)
            return a < b
        }.compactMap { $0["title"] as? String }
    }

    private func waitGone(_ e: XCUIElement, _ message: String) {
        let gone = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: e)
        XCTAssertEqual(XCTWaiter().wait(for: [gone], timeout: 5), .completed, message)
    }

    /// CORAL_TEST_SHOTS: a folder for screenshots of the states the test checks.
    private func shot(_ name: String) {
        guard let dir = ProcessInfo.processInfo.environment["CORAL_TEST_SHOTS"] else { return }
        let url = URL(fileURLWithPath: dir).appending(path: "\(name).png")
        try? FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
        XCTAssertNoThrow(try XCUIScreen.main.screenshot().pngRepresentation.write(to: url))
    }

    private func waitForValue(_ e: XCUIElement, _ value: String) {
        let set = XCTNSPredicateExpectation(predicate: NSPredicate(format: "value == %@", value), object: e)
        XCTAssertEqual(XCTWaiter().wait(for: [set], timeout: 5), .completed, "Repeat isn't \(value)")
    }

    func testUpNextStartsAfterThePlayingTrack() throws {
        let env = ProcessInfo.processInfo.environment
        guard let server = env["CORAL_TEST_SERVER"], let token = env["CORAL_TEST_DEBUG_TOKEN"], let album = env["CORAL_UPNEXT_ALBUM"] else {
            throw XCTSkip("needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and CORAL_UPNEXT_ALBUM")
        }
        let titles = try titles(server: server, token: token, album: album)
        XCTAssertGreaterThanOrEqual(titles.count, 3, "the album needs three tracks or more")
        XCTAssertEqual(Set(titles).count, titles.count, "the album's titles must differ")

        let app = XCUIApplication()
        app.launchArguments = ["-uitest-reset", "-autoplay-album", album]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launchEnvironment["MPV_AO"] = "null"
        app.launch()
        defer { app.terminate() }
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 20), "nothing played")
        app.buttons["Open now playing"].tap()
        let title = app.staticTexts["np-title"]
        XCTAssertTrue(title.wait(for: \.label, toEqual: titles[0], timeout: 10), "the album didn't start at track 1")

        // Track 1 plays: Up next starts with track 2, and track 1 has no row.
        let row = { (t: String) in app.buttons.matching(NSPredicate(format: "label == %@", t)).firstMatch }
        XCTAssertTrue(row(titles[1]).waitForExistence(timeout: 10), "track 2 isn't in Up next")
        XCTAssertFalse(row(titles[0]).exists, "the playing track has a row in Up next")
        XCTAssertFalse(app.staticTexts[lastLine].exists)
        shot("upnext-first")

        // Next to the last track: nothing follows it, so the line shows.
        for t in titles.dropFirst() {
            app.buttons["np-next"].tap()
            XCTAssertTrue(title.wait(for: \.label, toEqual: t, timeout: 10), "Next didn't move to \(t)")
        }
        XCTAssertTrue(app.staticTexts[lastLine].waitForExistence(timeout: 5), "no last-track line")
        XCTAssertFalse(row(titles[titles.count - 2]).exists, "a played track has a row in Up next")
        shot("upnext-last")

        // Repeat All, then Repeat One: the line goes and Up next stays empty (no row for track 1).
        let repeatButton = app.buttons["Repeat"]
        repeatButton.tap()
        waitForValue(repeatButton, "All")
        waitGone(app.staticTexts[lastLine], "the last-track line shows with Repeat All")
        XCTAssertFalse(row(titles[0]).exists, "Up next went back to track 1 with Repeat All")
        repeatButton.tap()
        waitForValue(repeatButton, "One")
        XCTAssertFalse(app.staticTexts[lastLine].exists, "the last-track line shows with Repeat One")
        XCTAssertFalse(row(titles[0]).exists, "Up next went back to track 1 with Repeat One")
        shot("upnext-last-repeat-one")
        repeatButton.tap()
        waitForValue(repeatButton, "Off")
        XCTAssertTrue(app.staticTexts[lastLine].waitForExistence(timeout: 5), "no last-track line with repeat off again")
    }
}
