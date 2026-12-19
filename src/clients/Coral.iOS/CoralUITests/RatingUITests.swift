import XCTest

/// Task 324 on a real server: play an album, tap a More like this row, then Like, Dislike and clear it from Now
/// playing, checking what the server saved each time. Needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and
/// CORAL_DESIGN_ALBUM (an album whose first track has recommendations). Skips without them.
final class RatingUITests: XCTestCase {
    private var server = "", token = ""

    /// The server's ratings, as [title, rating, source, seed track's title]. The seed is the album track whose More
    /// like this list ranks the pick highest.
    private func saved() throws -> [[String]] {
        var req = URLRequest(url: URL(string: server + "/api/recommendations/ratings")!)
        req.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        var out: Data?
        let done = expectation(description: "ratings")
        URLSession.shared.dataTask(with: req) { d, _, _ in out = d; done.fulfill() }.resume()
        wait(for: [done], timeout: 10)
        let list = try XCTUnwrap(try JSONSerialization.jsonObject(with: XCTUnwrap(out)) as? [[String: Any]])
        return list.map { r in
            [((r["track"] as? [String: Any])?["title"] as? String) ?? "", r["rating"] as? String ?? "",
             r["source"] as? String ?? "", ((r["seedTrack"] as? [String: Any])?["title"] as? String) ?? ""]
        }
    }

    private func waitForSaved(_ check: ([[String]]) -> Bool, _ message: String) throws {
        for _ in 0..<20 {
            if check(try saved()) { return }
            Thread.sleep(forTimeInterval: 0.5)
        }
        XCTFail("\(message): \(try saved())")
    }

    func testLikeDislikeAndClearFromNowPlaying() throws {
        let env = ProcessInfo.processInfo.environment
        guard let s = env["CORAL_TEST_SERVER"], let t = env["CORAL_TEST_DEBUG_TOKEN"], let album = env["CORAL_DESIGN_ALBUM"] else {
            throw XCTSkip("needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and CORAL_DESIGN_ALBUM")
        }
        server = s; token = t
        let app = XCUIApplication()
        app.launchArguments = ["-autoplay-album", album]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = s
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = t
        app.launchEnvironment["MPV_AO"] = "null"
        app.launch()
        XCTAssertTrue(app.buttons["Open now playing"].waitForExistence(timeout: 20), "nothing played")
        app.buttons["Open now playing"].tap()
        let title = app.staticTexts["np-title"]
        XCTAssertTrue(title.waitForExistence(timeout: 10))
        // An album track can't be rated.
        XCTAssertFalse(app.buttons["rate-like"].exists, "an album track has Like")

        let rows = app.buttons.matching(identifier: "similar-row")
        for _ in 0..<4 where !(rows.element(boundBy: 1).exists && rows.element(boundBy: 1).isHittable) { app.swipeUp(); sleep(1) }
        let rec = rows.element(boundBy: 1)
        XCTAssertTrue(rec.waitForExistence(timeout: 10), "no More like this rows")
        let picked = rec.label.components(separatedBy: ", ").first ?? ""
        try waitForSaved({ !$0.contains { $0[0] == picked } }, "\(picked) was rated before the test")
        rec.tap()
        sleep(2)
        app.buttons["Back to the top"].firstMatch.tap()
        sleep(2)
        XCTAssertEqual(title.label, picked)

        let like = app.buttons["rate-like"], dislike = app.buttons["rate-dislike"]
        XCTAssertTrue(like.waitForExistence(timeout: 5), "a More like this pick has no Like")
        like.tap()
        XCTAssertTrue(like.isSelected)
        try waitForSaved({ $0.contains { $0[0] == picked && $0[1] == "Up" && $0[2] == "MoreLikeThis" && !$0[3].isEmpty } }, "Like wasn't saved")

        dislike.tap()
        XCTAssertTrue(dislike.isSelected)
        XCTAssertFalse(like.isSelected)
        try waitForSaved({ $0.contains { $0[0] == picked && $0[1] == "Down" && $0[2] == "MoreLikeThis" } && !$0.contains { $0[0] == picked && $0[1] == "Up" } },
                         "Dislike didn't replace Like")

        dislike.tap()
        XCTAssertFalse(dislike.isSelected)
        try waitForSaved({ !$0.contains { $0[0] == picked } }, "the rating wasn't removed")
    }

    /// The playlist page's More like this: Like from a row's menu saves a rating for the playlist; choosing it again
    /// removes it. Needs CORAL_DESIGN_PLAYLIST too (a playlist of the user's with recommendations).
    func testLikeAPlaylistRecommendationFromItsMenu() throws {
        let env = ProcessInfo.processInfo.environment
        guard let s = env["CORAL_TEST_SERVER"], let t = env["CORAL_TEST_DEBUG_TOKEN"], let playlist = env["CORAL_DESIGN_PLAYLIST"] else {
            throw XCTSkip("needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN and CORAL_DESIGN_PLAYLIST")
        }
        server = s; token = t
        let app = XCUIApplication()
        // Opens the playlist page, with no ratings set by the design harness.
        app.launchArguments = ["-design-rating", "playlist-open"]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = s
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = t
        app.launchEnvironment["CORAL_DESIGN_PLAYLIST"] = playlist
        app.launch()
        XCTAssertTrue(app.staticTexts["More like this"].waitForExistence(timeout: 20))
        let add = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Add ' AND label ENDSWITH ' to this playlist'")).firstMatch
        XCTAssertTrue(add.waitForExistence(timeout: 10), "no recommendations")
        for _ in 0..<4 where !add.isHittable { app.swipeUp(); sleep(1) }
        let title = String(add.label.dropFirst(4).dropLast(17))
        let more = app.buttons["More options for \(title)"].firstMatch
        more.tap()
        app.buttons["Like"].firstMatch.tap()
        try waitForSaved({ $0.contains { $0[0] == title && $0[1] == "Up" && $0[2] == "PlaylistRecommendations" && $0[3].isEmpty } },
                         "the playlist rating wasn't saved")
        XCTAssertTrue(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@ AND label ENDSWITH ', Liked'", title + ", ")).firstMatch.exists,
                      "the row shows no Liked")
        more.tap()
        app.buttons["Like"].firstMatch.tap()
        try waitForSaved({ !$0.contains { $0[0] == title } }, "the playlist rating wasn't removed")
    }
}
