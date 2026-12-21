import XCTest

/// Opens an artist page and goes back, again and again, for main-thread numbers per transition (task 377).
/// A measurement run only: skipped unless CORAL_TEST_PERF=1. Run it on a Release build against the test server
/// (scripts/test-server.sh). XCTest's CPU and clock metrics give a number of their own. With CORAL_TEST_PERF_DIR set,
/// the app logs its main-thread CPU time there (MainThreadMeter) and the test writes when each push and pop starts;
/// scripts/perf-report.py turns the two files into milliseconds per transition.
/// CORAL_TEST_PERF_ROUNDS sets how many push and pop pairs one measure block does (default 5).
final class NavigationPerfUITests: CoralUITestCase {
    private var marks: FileHandle?

    private func mark(_ what: String) { marks?.write(Data("\(Date().timeIntervalSince1970) \(what)\n".utf8)) }

    func testOpenArtistAndBack() throws {
        guard env["CORAL_TEST_PERF"] != nil else { throw XCTSkip("A measurement run only. Set CORAL_TEST_PERF=1.") }
        guard env["CORAL_TEST_SERVER"] != nil, env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"] != nil else {
            throw XCTSkip(TestLibrary.needsServer)
        }
        if let dir = env["CORAL_TEST_PERF_DIR"] {
            try FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
            // signIn() relaunches the app with this environment.
            app.launchEnvironment["CORAL_DEBUG_MAIN_THREAD_LOG"] = dir + "/main-thread.txt"
            FileManager.default.createFile(atPath: dir + "/marks.txt", contents: nil)
            marks = FileHandle(forWritingAtPath: dir + "/marks.txt")
        }
        signIn()

        tapButton("Artists", timeout: 20)
        let row = app.buttons.matching(NSPredicate(format: "label ENDSWITH ' release' OR label ENDSWITH ' releases'")).firstMatch
        XCTAssertTrue(row.appears(within: 30), "no artist row")
        let back = app.buttons["Back to Artists"]
        let rounds = Int(env["CORAL_TEST_PERF_ROUNDS"] ?? "") ?? 5
        func round() {
            mark("push")
            row.tap()
            XCTAssertTrue(back.appears(within: 10), "the artist page didn't open")
            mark("pop")
            back.tap()
            XCTAssertTrue(back.disappears(within: 10), "back didn't reach Artists")
        }
        round()   // warm up: the first open loads the artist and its covers
        let options = XCTMeasureOptions()
        options.iterationCount = 5
        measure(metrics: [XCTCPUMetric(application: app), XCTClockMetric()], options: options) {
            for _ in 0..<rounds { round() }
            mark("end")
        }
    }

    /// Task 386: scrolls an album page up and down, then skips tracks on Now playing, for main-thread numbers and
    /// the count of colour searches while it runs. Same switches as above. With CORAL_TEST_PERF_DIR set, the app also
    /// logs "<unix time> <searches so far>" to searches.txt (DEBUG), and the test marks "scroll", "skip" and "end".
    func testScrollAlbumAndChangeTracks() throws {
        guard env["CORAL_TEST_PERF"] != nil else { throw XCTSkip("A measurement run only. Set CORAL_TEST_PERF=1.") }
        guard env["CORAL_TEST_SERVER"] != nil, env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"] != nil else {
            throw XCTSkip(TestLibrary.needsServer)
        }
        if let dir = env["CORAL_TEST_PERF_DIR"] {
            try FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
            app.launchEnvironment["CORAL_DEBUG_MAIN_THREAD_LOG"] = dir + "/main-thread.txt"
            app.launchEnvironment["CORAL_DEBUG_SEARCH_LOG"] = dir + "/searches.txt"
            FileManager.default.createFile(atPath: dir + "/marks.txt", contents: nil)
            marks = FileHandle(forWritingAtPath: dir + "/marks.txt")
            app.launch()   // again, with the logs
        }
        signIn()
        let album = try albumToPlay()
        openAlbum(album)
        tapWhenReady(app.buttons["Play " + album], "Play \(album)")
        XCTAssertTrue(app.buttons["Open now playing"].firstMatch.appears(within: 20), "nothing played")
        settle()

        let rounds = Int(env["CORAL_TEST_PERF_ROUNDS"] ?? "") ?? 5
        for _ in 0..<rounds {
            mark("scroll")
            app.swipeUp(velocity: .slow)
            app.swipeDown(velocity: .slow)
        }
        openNowPlaying()
        let next = app.buttons["np-next"]
        for _ in 0..<rounds {
            mark("skip")
            let title = app.staticTexts.matching(identifier: "np-title").firstMatch.label
            tapWhenReady(next, "Next track")
            _ = waitForLabel(of: app.staticTexts.matching(identifier: "np-title").firstMatch, toLeave: title)
            settle()
        }
        mark("end")
    }
}
