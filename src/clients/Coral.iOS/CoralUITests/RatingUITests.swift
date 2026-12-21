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
        req.timeoutInterval = 10
        // A semaphore, not an XCTest expectation: waitForSaved calls this from inside XCTWaiter's predicate.
        var out: Data?
        let done = DispatchSemaphore(value: 0)
        URLSession.shared.dataTask(with: req) { d, _, _ in out = d; done.signal() }.resume()
        done.wait()
        let list = try XCTUnwrap(try JSONSerialization.jsonObject(with: XCTUnwrap(out)) as? [[String: Any]])
        return list.map { r in
            [((r["track"] as? [String: Any])?["title"] as? String) ?? "", r["rating"] as? String ?? "",
             r["source"] as? String ?? "", ((r["seedTrack"] as? [String: Any])?["title"] as? String) ?? ""]
        }
    }

    /// Waits until the server's ratings pass the check (10 s at most).
    private func waitForSaved(_ check: ([[String]]) -> Bool, _ message: String) throws {
        // XCTWaiter re-checks the predicate on its own schedule, so this doesn't send requests back to back.
        let completed = withoutActuallyEscaping(check) { check in
            let isSaved = XCTNSPredicateExpectation(predicate: NSPredicate { _, _ in (try? self.saved()).map(check) ?? false }, object: nil)
            return XCTWaiter().wait(for: [isSaved], timeout: 10) == .completed
        }
        if completed { return }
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
        app.launchEnvironment["CORAL_UITEST"] = "1"
        app.launch()
        XCTAssertTrue(app.buttons["Open now playing"].appears(within: 20), "nothing played")
        app.buttons["Open now playing"].tap()
        let title = app.staticTexts["np-title"]
        XCTAssertTrue(title.appears(within: 10))
        // An album track can't be rated.
        XCTAssertFalse(app.buttons["rate-like"].exists, "an album track has Like")

        let rows = app.buttons.matching(identifier: "similar-row")
        app.scrollTo(rows.element(boundBy: 1), swipes: 4)
        let rec = rows.element(boundBy: 1)
        XCTAssertTrue(rec.appears(within: 10), "no More like this rows")
        // The playing title is the pick's: a row's label can't be split at its first comma (a title can have one).
        let before = title.label
        rec.tap()
        XCTAssertTrue(waitUntil { title.label != before }, "the pick didn't start")
        let picked = title.label
        XCTAssertTrue(rec.label.hasPrefix(picked + ", "), "\(picked) isn't the tapped row \(rec.label)")
        try waitForSaved({ !$0.contains { $0[0] == picked } }, "\(picked) was rated before the test")
        app.buttons["Back to the top"].firstMatch.tap()
        XCTAssertTrue(waitUntil(timeout: 5) { title.isHittable }, "Back to the top didn't scroll up")
        app.settle()
        XCTAssertEqual(title.label, picked)

        let like = app.buttons["rate-like"], dislike = app.buttons["rate-dislike"]
        XCTAssertTrue(like.appears(within: 5), "a More like this pick has no Like")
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
        app.launchEnvironment["CORAL_UITEST"] = "1"
        app.launch()
        XCTAssertTrue(app.staticTexts["More like this"].appears(within: 20))
        let add = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Add ' AND label ENDSWITH ' to this playlist'")).firstMatch
        XCTAssertTrue(add.appears(within: 10), "no recommendations")
        app.scrollTo(add, swipes: 4)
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
