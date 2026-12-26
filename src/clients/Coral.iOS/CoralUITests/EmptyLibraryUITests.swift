import XCTest

/// The library tabs on a server with no music, and its first scan. Needs a new server with no music:
/// CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN (an admin's). CORAL_TEST_EMPTY_MUSIC, a folder on that server,
/// makes the last step add it: the server is not empty after that.
final class EmptyLibraryUITests: CoralUITestCase {
    override func prepareLaunch() {
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_EMPTY_SERVER"]
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = env["CORAL_TEST_EMPTY_TOKEN"]
    }

    func testAnEmptyLibrarySaysSoAndTheFirstScanFillsIt() async throws {
        guard let server = env["CORAL_TEST_EMPTY_SERVER"], let token = env["CORAL_TEST_EMPTY_TOKEN"] else {
            throw XCTSkip("Needs a server with no music: CORAL_TEST_EMPTY_SERVER and CORAL_TEST_EMPTY_TOKEN.")
        }
        XCTAssertTrue(app.staticTexts["Add your music"].firstMatch.appears(within: 20), "Home doesn't say it is empty")
        XCTAssertFalse(app.staticTexts["Loading your library…"].firstMatch.exists)
        settledShot("empty-server-home")
        tapButton("Library")
        // Both tabs say it: the one on screen can be tapped.
        XCTAssertTrue(waitUntil(timeout: 10) { app.staticTexts.matching(identifier: "Add your music").allElementsBoundByIndex.contains { $0.isHittable } }, "Library doesn't say it is empty")
        XCTAssertFalse(app.buttons["library-albums"].exists, "an empty library shows its tiles")
        settledShot("empty-server-library")

        tapButton("Home")
        XCTAssertTrue(app.staticTexts["Add your music"].firstMatch.appears(within: 10))
        tapButton("Add a music folder")   // every tab has one; this taps the one on screen
        XCTAssertTrue(app.navigationBars["Music folders"].appears(within: 10), "the pill doesn't open Music folders")
        settledShot("empty-server-folders")

        guard let music = env["CORAL_TEST_EMPTY_MUSIC"] else { return }
        // Added while Settings is open, as a user does it: Coral asks for the scans when Settings closes. (On an empty Home
        // it asks every 10 s, and a small scan can start and end in between.)
        var request = URLRequest(url: try XCTUnwrap(URL(string: server + "/api/music-folders")))
        request.httpMethod = "POST"
        request.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        request.setValue("application/json", forHTTPHeaderField: "Content-Type")
        request.httpBody = try JSONSerialization.data(withJSONObject: ["path": music])
        let (_, response) = try await URLSession.shared.data(for: request)
        XCTAssertEqual((response as? HTTPURLResponse)?.statusCode, 201)
        tapWhenReady(app.navigationBars["Music folders"].buttons.firstMatch, "Settings")
        tapWhenReady(app.buttons["Done"].firstMatch, "Done")
        // Nothing is touched from here on.
        let line = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH 'Scanning' OR label == 'Waiting to scan'")).firstMatch
        if !line.appears(within: 15) { shot("no-scan-line"); print(app.debugDescription) }
        XCTAssertTrue(line.exists, "no scan line")
        shot("first-scan-line")
        XCTAssertTrue(app.staticTexts["Recently added"].firstMatch.appears(within: 90), "the music doesn't appear by itself")
        settledShot("first-scan-music")
    }
}
