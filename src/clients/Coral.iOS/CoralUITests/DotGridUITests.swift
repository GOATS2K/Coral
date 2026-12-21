import XCTest

/// Task 376: walks the pages that draw a dot grid (album, artist, a second album, Now playing, Queue, Equalizer) on a
/// real server and shoots each one. The app logs "dot grids breathing: N" (category ui) when the count changes,
/// so the log of a run shows that covered pages stop. Needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and
/// CORAL_TEST_DEBUG_ALBUM (an album id that plays at launch). CORAL_TEST_SHOTS is the folder for the PNGs.
/// Read the log with `log stream --level debug --predicate 'subsystem == "app.coral.ios" AND category == "ui"'`.
@MainActor
final class DotGridUITests: XCTestCase {
    private let env = ProcessInfo.processInfo.environment
    private var app: XCUIApplication!

    private func shot(_ name: String) {
        print("DotGridUITests: \(name) at \(Date().timeIntervalSince1970)")
        guard let folder = env["CORAL_TEST_SHOTS"] else { return }
        let dir = URL(fileURLWithPath: folder)
        try? FileManager.default.createDirectory(at: dir, withIntermediateDirectories: true)
        do { try XCUIScreen.main.screenshot().pngRepresentation.write(to: dir.appending(path: "\(name).png")) } catch {
            XCTFail("Could not write \(name).png: \(error.localizedDescription)")
        }
    }

    /// Taps the first hittable match.
    private func tap(_ query: XCUIElementQuery, _ what: String, timeout: TimeInterval = 15) {
        let found = expectation(for: NSPredicate { _, _ in query.allElementsBoundByIndex.contains { $0.exists && $0.isHittable } },
                                evaluatedWith: nil)
        wait(for: [found], timeout: timeout)
        guard let e = query.allElementsBoundByIndex.first(where: { $0.exists && $0.isHittable }) else { return XCTFail("no \(what)") }
        e.tap()
    }

    private func label(_ format: String, _ args: any CVarArg...) -> XCUIElementQuery {
        app.buttons.matching(NSPredicate(format: format, argumentArray: args))
    }

    func testShotsPagesWithTheGrid() throws {
        guard let server = env["CORAL_TEST_SERVER"], let token = env["CORAL_TEST_DEBUG_TOKEN"], let album = env["CORAL_TEST_DEBUG_ALBUM"] else {
            throw XCTSkip("needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and CORAL_TEST_DEBUG_ALBUM")
        }
        continueAfterFailure = false
        app = XCUIApplication()
        // CORAL_TEST_THEME (Light, Dark or System) sets the app's appearance.
        app.launchArguments = ["-autoplay-album", album] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launchEnvironment["MPV_AO"] = "null"
        app.launch()

        let mini = app.buttons["Open now playing"].firstMatch
        XCTAssertTrue(mini.waitForExistence(timeout: 30), "nothing played")
        shot("1-home")

        // Album page, from Now playing's menu.
        mini.tap()
        tap(label("label == 'More options'"), "Now playing's menu")
        tap(label("label BEGINSWITH 'Go to album'"), "Go to album")
        XCTAssertTrue(label("label BEGINSWITH 'Shuffle '").firstMatch.waitForExistence(timeout: 15), "no album page")
        shot("2-album")

        // Its artist, then the artist's first album: two pages under the top one.
        let artist = app.buttons.matching(identifier: "album-artist").firstMatch
        XCTAssertTrue(artist.waitForExistence(timeout: 10), "no artist line")
        let name = artist.label
        tap(app.buttons.matching(identifier: "album-artist"), "the album's artist")
        XCTAssertTrue(label("label == %@", "Shuffle " + name).firstMatch.waitForExistence(timeout: 15), "no artist page")
        shot("3-artist")
        tap(label("label CONTAINS ', ' AND NOT (label BEGINSWITH 'Back to') AND NOT (label BEGINSWITH 'More options')"), "an album row")
        XCTAssertTrue(label("label BEGINSWITH 'Shuffle '").firstMatch.waitForExistence(timeout: 15), "no second album page")
        shot("4-album-deep")

        // Now playing over the stack, then the Queue and the Equalizer over Now playing.
        tap(app.buttons.matching(identifier: "Open now playing"), "the mini player")
        XCTAssertTrue(app.buttons["np-play"].waitForExistence(timeout: 10))
        shot("5-now-playing")
        tap(label("label == 'See all of the queue'"), "See all of the queue", timeout: 20)
        XCTAssertTrue(label("label == 'Back to now playing'").firstMatch.waitForExistence(timeout: 10))
        shot("6-queue")
        tap(label("label == 'Back to now playing'"), "the Queue's back button")
        tap(label("label == 'More options'"), "Now playing's menu")
        tap(label("label BEGINSWITH 'Equalizer'"), "Equalizer")
        XCTAssertTrue(app.descendants(matching: .any)["Automatic preamp"].firstMatch.waitForExistence(timeout: 10), "no Equalizer")
        shot("7-equalizer")
        tap(label("label CONTAINS 'Now playing'"), "the Equalizer's back button")
        tap(label("label == 'Close player'"), "Close player")
        XCTAssertTrue(label("label BEGINSWITH 'Shuffle '").firstMatch.waitForExistence(timeout: 10))
        shot("8-back-to-album")
    }
}
