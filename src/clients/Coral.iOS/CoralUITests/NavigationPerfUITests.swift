import XCTest

/// Opens an artist page and goes back, again and again, for main-thread numbers per transition (task 377).
/// Run it on a Release build against the test server (scripts/test-server.sh) and `sample` the app while it runs.
/// XCTest's CPU and clock metrics give a number without `sample`. With CORAL_TEST_PERF_DIR set, the app logs its
/// main-thread CPU time there (MainThreadMeter) and the test writes when each push and pop starts; scripts/perf-report.py
/// turns the two files into milliseconds per transition.
/// CORAL_TEST_PERF_ROUNDS sets how many push and pop pairs one measure block does (default 5).
final class NavigationPerfUITests: XCTestCase {
    let env = ProcessInfo.processInfo.environment
    var app: XCUIApplication!
    var marks: FileHandle?

    func mark(_ what: String) { marks?.write(Data("\(Date().timeIntervalSince1970) \(what)\n".utf8)) }

    override func setUpWithError() throws {
        continueAfterFailure = false
        guard env["CORAL_TEST_PERF"] != nil else { throw XCTSkip("A measurement run only. Set CORAL_TEST_PERF=1.") }
        guard let server = env["CORAL_TEST_SERVER"], let token = env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"] else {
            throw XCTSkip(TestLibrary.needsServer)
        }
        app = XCUIApplication()
        app.launchArguments = ["-uitest-reset"]
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
        app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
        if let dir = env["CORAL_TEST_PERF_DIR"] {
            try FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
            app.launchEnvironment["CORAL_DEBUG_MAIN_THREAD_LOG"] = dir + "/main-thread.txt"
            FileManager.default.createFile(atPath: dir + "/marks.txt", contents: nil)
            marks = FileHandle(forWritingAtPath: dir + "/marks.txt")
        }
        app.launch()
    }

    override func tearDown() {
        app?.terminate()
        super.tearDown()
    }

    func testOpenArtistAndBack() throws {
        XCTAssertTrue(app.staticTexts["Recently added"].waitForExistence(timeout: 90), "no hub")
        let tab = app.buttons.matching(identifier: "Artists").firstMatch
        XCTAssertTrue(tab.waitForExistence(timeout: 10))
        tab.tap()
        let row = app.buttons.matching(NSPredicate(format: "label ENDSWITH ' release' OR label ENDSWITH ' releases'")).firstMatch
        XCTAssertTrue(row.waitForExistence(timeout: 30), "no artist row")
        let back = app.buttons["Back to Artists"]
        let rounds = Int(env["CORAL_TEST_PERF_ROUNDS"] ?? "") ?? 5
        func round() {
            mark("push")
            row.tap()
            XCTAssertTrue(back.waitForExistence(timeout: 10), "the artist page didn't open")
            mark("pop")
            back.tap()
            let gone = XCTNSPredicateExpectation(predicate: NSPredicate(format: "exists == false"), object: back)
            XCTAssertEqual(XCTWaiter.wait(for: [gone], timeout: 10), .completed, "back didn't reach Artists")
        }
        round()   // warm up: the first open loads the artist and its covers
        let options = XCTMeasureOptions()
        options.iterationCount = 5
        measure(metrics: [XCTCPUMetric(application: app), XCTClockMetric()], options: options) {
            for _ in 0..<rounds { round() }
            mark("end")
        }
    }
}
