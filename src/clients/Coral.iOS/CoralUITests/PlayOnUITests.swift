import XCTest

/// Play on another device.
final class PlayOnUITests: CoralUITestCase {
    /// Play on against a pretend second device, "saturn" (a SignalR client the test steers through a command
    /// file). Local only: needs CORAL_TEST_FAKE_DIR (the fake's work folder), CORAL_TEST_DEBUG_TOKEN (a native iOS
    /// session on CORAL_TEST_SERVER) and CORAL_TEST_DEBUG_ALBUM. Ends with saturn quitting.
    func testPlayOn() throws {
        guard let dir = env["CORAL_TEST_FAKE_DIR"], let token = TestLibrary.sessionToken(env), let album = env["CORAL_TEST_DEBUG_ALBUM"],
              let server = env["CORAL_TEST_SERVER"] else { throw XCTSkip("needs the fake Play on device") }
        let cmd = URL(fileURLWithPath: dir).appending(path: "cmd"), logFile = URL(fileURLWithPath: dir).appending(path: "log")
        func fake(_ line: String) {
            let h = try! FileHandle(forWritingTo: cmd); h.seekToEndOfFile(); h.write(Data((line + "\n").utf8)); try? h.close()
        }
        func log() -> [Substring] { ((try? String(contentsOf: logFile, encoding: .utf8)) ?? "").split(separator: "\n") }
        /// Waits for the fake to log a line containing `text` after line `from`.
        func saturnLogs(_ text: String, from: Int, timeout: TimeInterval = 10) -> Bool {
            let deadline = Date().addingTimeInterval(timeout)
            while Date() < deadline {
                if log().dropFirst(from).contains(where: { $0.contains(text) }) { return true }
                _ = app.wait(for: .runningForeground, timeout: 0.3)
            }
            return false
        }
        func banner(_ prefix: String) -> XCUIElement {
            app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch
        }
        app.terminate()
        app.launchArguments = ["-autoplay-album", album] + (env["CORAL_TEST_THEME"].map { ["-theme", $0] } ?? [])
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        app.launch()
        XCTAssertTrue(app.buttons["Open now playing"].appears(within: 20), "nothing played")
        openNowPlaying()

        // The Play on sheet: this iPhone (ticked), then saturn.
        app.buttons["Play on"].tap()
        XCTAssertTrue(app.buttons["saturn"].appears(within: 5), "saturn isn't in Play on")
        shot("play-on-menu")
        var mark = log().count
        app.buttons["saturn"].tap()
        let pill = app.buttons["Playing on saturn. Change where music plays"]
        XCTAssertTrue(pill.appears(within: 10), "no saturn pill after Play on saturn")
        XCTAssertTrue(saturnLogs("TakeOver play true", from: mark), "saturn wasn't asked to take over")
        shot("play-on-menu-elsewhere")
        app.closePlayOn()
        shot("play-on-playing-elsewhere")

        // Playing elsewhere: the controls drive saturn.
        mark = log().count
        app.buttons["np-play"].tap()
        XCTAssertTrue(saturnLogs(#""kind":"Pause""#, from: mark), "Pause didn't reach saturn")
        XCTAssertTrue(app.buttons["np-play"].wait(for: \.label, toEqual: "Play", timeout: 5), "the play button didn't follow saturn")
        mark = log().count
        app.buttons["np-play"].tap()
        XCTAssertTrue(saturnLogs(#""kind":"Play""#, from: mark), "Play didn't reach saturn")
        app.buttons["Close player"].tap()
        let mini = app.buttons["Second Tone, playing on saturn"].exists ? app.buttons["Second Tone, playing on saturn"]
            : app.buttons.matching(NSPredicate(format: "label ENDSWITH ', playing on saturn'")).firstMatch
        XCTAssertTrue(mini.appears(within: 5), "the mini player doesn't say saturn")
        shot("play-on-mini-elsewhere")

        // Back to this iPhone.
        mini.tap()
        XCTAssertTrue(pill.appears(within: 5))
        pill.tap()
        mark = log().count
        tapButton("This iPhone")
        XCTAssertTrue(saturnLogs("Stop", from: mark), "saturn wasn't stopped")
        XCTAssertTrue(app.buttons["Play on"].appears(within: 10), "the pill stayed after This iPhone")
        app.closePlayOn()

        // Transfer failed: saturn doesn't answer.
        fake("deaf")
        app.buttons["Play on"].tap()
        app.buttons["saturn"].tap()
        // Connecting: the spinner on saturn's row while it doesn't answer.
        XCTAssertTrue(app.descendants(matching: .any)["Connecting to saturn"].appears(within: 3), "no connecting spinner")
        shot("play-on-connecting")
        XCTAssertTrue(banner("Couldn’t play on saturn").appears(within: 15), "no Couldn't play banner")
        // Transfer failed: the sheet closes so the banner isn't under it.
        XCTAssertTrue(app.staticTexts["play-on-title"].disappears(within: 3), "Play on stayed open after the failure")
        shot("play-on-transfer-failed")
        closeNotice(banner("Couldn’t play on saturn"), "the Couldn't play banner")
        fake("deaf off")

        // Went offline: saturn plays, then quits; after the server's 20 s grace the phone offers Play here.
        app.buttons["Play on"].tap()
        app.buttons["saturn"].tap()
        XCTAssertTrue(pill.appears(within: 10))
        app.closePlayOn()
        // A whole-request problem for another reason than NotDownloaded: one line.
        fake("problem none")
        XCTAssertTrue(banner("Couldn’t play this on saturn").appears(within: 10), "no whole-request problem banner")
        shot("play-on-problem")
        fake("quit")
        XCTAssertTrue(banner("saturn went offline").appears(within: 40), "no went offline banner")
        shot("play-on-went-offline")
        // It stays when its text is tapped.
        banner("saturn went offline").tap()
        XCTAssertTrue(app.buttons["Play here"].exists, "tapping went offline dismissed it")
        app.buttons["Play here"].tap()
        XCTAssertTrue(app.buttons["Play on"].appears(within: 5))
        XCTAssertTrue(app.buttons["np-play"].wait(for: \.label, toEqual: "Pause", timeout: 10), "Play here didn't play")
        shot("play-on-played-here")

        // The Play on sheet alone: nobody else online.
        app.buttons["Play on"].tap()
        XCTAssertTrue(app.staticTexts["Open Coral on another device to play there."].appears(within: 5), "no alone line")
        shot("play-on-alone")
        app.closePlayOn()

        // Went offline again, after saturn came back and played: a pull down closes the card.
        fake("play")
        XCTAssertTrue(pill.appears(within: 10), "no saturn pill after saturn played")
        fake("quit")
        XCTAssertTrue(banner("saturn went offline").appears(within: 40), "no second went offline banner")
        let card = banner("saturn went offline").coordinate(withNormalizedOffset: CGVector(dx: 0.3, dy: 0.5))
        card.press(forDuration: 0.05, thenDragTo: card.withOffset(CGVector(dx: 0, dy: 120)))
        XCTAssertTrue(banner("saturn went offline").disappears(within: 5), "a pull down didn't close the card")
    }
}
