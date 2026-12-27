import XCTest

/// Task 561: the queue follows when the playlist that plays is reordered.
final class PlaylistReorderUITests: CoralUITestCase {
    /// Needs a session by token (scripts/test-server.sh): the test makes its playlist through the API.
    func testUpNextFollowsAReorder() async throws {
        guard let server = env["CORAL_TEST_SERVER"], let token = env["CORAL_TEST_DEBUG_TOKEN"] else { throw XCTSkip("needs a debug session") }
        let name = "UI reorder \(Int(Date().timeIntervalSince1970) % 100000)"
        let id = try await makePlaylist(name, server: server, token: token)
        addTeardownBlock { _ = try? await Self.call("DELETE", "/api/playlists/\(id)", server: server, token: token) }

        signIn()
        tapButton("Playlists")
        let play = app.buttons["Play \(name)"].firstMatch
        tap(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name)).firstMatch, opens: play, "the playlist")
        tapWhenReady(play, "Play")
        XCTAssertTrue(app.buttons["Pause \(name)"].firstMatch.appears(within: 10), "the playlist didn't start")
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch.label
        let (heard, at) = (seconds(), Date())
        app.swipeUp(); settle()
        let before = upNext()
        XCTAssertEqual(before.count, 4, "\(before)")
        shot("reorder-upnext-before")
        app.swipeDown(); settle()
        tapWhenReady(app.buttons["Close player"].firstMatch, "Close player")
        settle()

        tapWhenReady(app.buttons["More options"].firstMatch, "the playlist page's menu")
        tapWhenReady(app.buttons["Edit"].firstMatch, "Edit")
        XCTAssertTrue(app.buttons["Done"].firstMatch.appears(within: 5))
        settle(); app.swipeUp(); settle()
        // The last track to second place.
        let handles = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Reorder '"))
        handles.element(boundBy: 4).press(forDuration: 0.7, thenDragTo: handles.element(boundBy: 1), withVelocity: .slow, thenHoldForDuration: 0.5)
        settle()
        shot("reorder-edit")
        tapWhenReady(app.buttons["Done"].firstMatch, "Done")
        settle()

        openNowPlaying()
        XCTAssertEqual(app.staticTexts["np-title"].firstMatch.label, title, "the playing track changed")
        XCTAssertEqual(app.buttons["np-play"].label, "Pause", "the music stopped")
        // It played on: as far as the clock.
        XCTAssertEqual(Double(seconds() - heard), Date().timeIntervalSince(at), accuracy: 4, "the playing track jumped or stopped")
        app.swipeUp(); settle()
        XCTAssertEqual(upNext(), [before[3], before[0], before[1], before[2]])
        shot("reorder-upnext-after")
        app.swipeDown(); settle()
        tapWhenReady(app.buttons["np-next"].firstMatch, "Next")
        XCTAssertTrue(waitForLabel(of: app.staticTexts["np-title"].firstMatch, toLeave: title), "Next didn't change the track")
        XCTAssertEqual(app.staticTexts["np-title"].firstMatch.label, before[3])
    }

    /// The seek bar's position ("1:05 of 4:40").
    private func seconds() -> Int {
        let value = app.descendants(matching: .any)["Seek"].firstMatch.value as? String ?? ""
        let parts = value.prefix { $0.isNumber || $0 == ":" }.split(separator: ":").compactMap { Int($0) }
        XCTAssertEqual(parts.count, 2, "the seek bar says \(value)")
        return parts.reduce(0) { $0 * 60 + $1 }
    }

    private func upNext() -> [String] { app.buttons.matching(identifier: "upnext-row").allElementsBoundByIndex.map(\.label) }

    /// Five long tracks of one album, so none ends during the test.
    private func makePlaylist(_ name: String, server: String, token: String) async throws -> String {
        struct Album: Decodable { let id: String }
        struct Tracks: Decodable { struct Track: Decodable { let id: String; let title: String; let durationInSeconds: Int }; let tracks: [Track] }
        struct Made: Decodable { let id: String }
        let albums = try JSONDecoder().decode([Album].self, from: await Self.call("GET", "/api/albums/all", server: server, token: token))
        for a in albums {
            let all = try JSONDecoder().decode(Tracks.self, from: await Self.call("GET", "/api/albums/\(a.id)", server: server, token: token))
            let long = all.tracks.filter { $0.durationInSeconds >= 150 }.prefix(5)
            guard Set(long.map(\.title)).count == 5 else { continue }
            let body = try JSONSerialization.data(withJSONObject: ["name": name, "trackIds": long.map(\.id)])
            return try JSONDecoder().decode(Made.self, from: await Self.call("POST", "/api/playlists", server: server, token: token, body: body)).id
        }
        throw XCTSkip("no album with five long tracks")
    }

    private nonisolated static func call(_ method: String, _ path: String, server: String, token: String, body: Data? = nil) async throws -> Data {
        var r = URLRequest(url: try XCTUnwrap(URL(string: server + path)))
        r.httpMethod = method
        r.httpBody = body
        r.setValue("Bearer \(token)", forHTTPHeaderField: "Authorization")
        r.setValue("application/json", forHTTPHeaderField: "Content-Type")
        let (data, answer) = try await URLSession.shared.data(for: r)
        guard let code = (answer as? HTTPURLResponse)?.statusCode, code < 300 else { throw URLError(.badServerResponse) }
        return data
    }
}
