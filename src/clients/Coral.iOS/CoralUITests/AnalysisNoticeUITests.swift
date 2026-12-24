import XCTest

/// Home's card for the first sound analysis, and the time left in Settings › Sound analysis, on a real server.
/// The test starts a fresh analysis of the whole library, so it runs only with CORAL_TEST_ANALYSE=1, against a
/// scratch server (.kiruna/scratch-api.sh), never the shared one.
final class AnalysisNoticeUITests: CoralUITestCase {
    private var card: XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Your music is ready to play.")).firstMatch
    }

    /// One track at once, then every album to analyse: a first analysis with the whole library waiting.
    private func analyseEverything() throws {
        guard env["CORAL_TEST_ANALYSE"] == "1" else { throw XCTSkip("Starts a full analysis. Set CORAL_TEST_ANALYSE=1 on a scratch server.") }
        guard let s = env["CORAL_TEST_SERVER"], let server = URL(string: s), let token = TestLibrary.sessionToken(env) else {
            throw XCTSkip("Needs CORAL_TEST_SERVER and a token.")
        }
        func request(_ method: String, _ path: String, _ body: [String: Any]? = nil) -> URLRequest {
            var r = URLRequest(url: server.appending(path: path))
            r.httpMethod = method
            r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
            if let body {
                r.setValue("application/json", forHTTPHeaderField: "Content-Type")
                r.httpBody = try? JSONSerialization.data(withJSONObject: body)
            }
            return r
        }
        _ = TestHTTP.send(request("PUT", "api/sound-analysis/concurrency", ["maxConcurrentInstances": 1]))
        let albums = TestHTTP.send(request("GET", "api/albums/all")).data
            .flatMap { try? JSONSerialization.jsonObject(with: $0) as? [[String: Any]] } ?? []
        XCTAssertFalse(albums.isEmpty, "the server has no albums")
        for a in albums.compactMap({ $0["id"] as? String }) {
            _ = TestHTTP.send(request("POST", "api/albums/\(a)/analyse"))
        }
    }

    func testCardShowsAndHideIsForGood() throws {
        try analyseEverything()
        signIn()
        // Home reads the status every minute while idle, so a run that started just now shows within one.
        XCTAssertTrue(card.appears(within: 90), "no analysis card on Home")
        shot("analysis-card")
        tapWhenReady(app.buttons["Hide"].firstMatch, "Hide on the analysis card")
        XCTAssertTrue(card.disappears(within: 5), "the card stayed after Hide")

        // A relaunch keeps it closed.
        app.terminate()
        app.launchArguments = []
        app.launch()
        waitForHub()
        XCTAssertFalse(card.appears(within: 15), "the card came back after a relaunch")
    }

    func testSettingsShowsTheServersTimeLeft() throws {
        try analyseEverything()
        signIn()
        app.buttons["Account"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Done"].firstMatch.appears(within: 5), "Settings didn't open")
        let link = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Sound analysis")).firstMatch
        if !link.isHittable { app.swipeUp() }
        tapWhenReady(link, "Sound analysis in Settings")
        // The server knows the time after 10 tracks over 2 minutes.
        let left = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS %@", " left")).firstMatch
        XCTAssertTrue(left.appears(within: 240), "no time left in Sound analysis")
        shot("analysis-settings")
    }
}
