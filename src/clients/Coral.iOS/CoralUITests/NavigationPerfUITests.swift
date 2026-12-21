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

    /// Task 386: opens every album in the library one after another, for the cache sizes and the app's memory.
    /// CORAL_TEST_PERF_DIR gets cache.txt (DEBUG): "<unix time> <footprint MB> <glows> <cover colours>" each second,
    /// and marks.txt: "<unix time> album <n>". CORAL_TEST_GLOW_LIMIT and CORAL_TEST_COLOR_LIMIT lower the caches'
    /// limits, so a small library reaches them. CORAL_TEST_MAX_ALBUMS opens fewer albums. With CORAL_TEST_PLAYLIST, ends on that playlist's page, shot as "playlist" (CORAL_TEST_SHOTS).
    func testOpenEveryAlbum() throws {
        guard env["CORAL_TEST_PERF"] != nil else { throw XCTSkip("A measurement run only. Set CORAL_TEST_PERF=1.") }
        guard env["CORAL_TEST_SERVER"] != nil, env["CORAL_TEST_DEBUG_TOKEN"] ?? env["CORAL_TEST_TOKEN"] != nil else {
            throw XCTSkip(TestLibrary.needsServer)
        }
        if let dir = env["CORAL_TEST_PERF_DIR"] {
            try FileManager.default.createDirectory(atPath: dir, withIntermediateDirectories: true)
            app.launchEnvironment["CORAL_DEBUG_CACHE_LOG"] = dir + "/cache.txt"
            if let n = env["CORAL_TEST_GLOW_LIMIT"] { app.launchEnvironment["CORAL_DEBUG_GLOW_LIMIT"] = n }
            if let n = env["CORAL_TEST_COLOR_LIMIT"] { app.launchEnvironment["CORAL_DEBUG_COLOR_LIMIT"] = n }
            // CORAL_TEST_THEME (Light, Dark or System) sets the app's appearance, for the playlist shot.
            if let theme = env["CORAL_TEST_THEME"] { app.launchArguments += ["-theme", theme] }
            FileManager.default.createFile(atPath: dir + "/marks.txt", contents: nil)
            marks = FileHandle(forWritingAtPath: dir + "/marks.txt")
            app.launch()   // again, with the log
        }
        signIn()
        // Every album row on the Albums tab ("<name>, <artist> · <year>"), top to bottom: open it, go back, and swipe on
        // when the visible ones are done.
        let names = try TestLibrary.albumNames(env)
        tapButton("Albums")
        let cards = app.buttons.matching(NSCompoundPredicate(orPredicateWithSubpredicates: names.flatMap { name in
            [NSPredicate(format: "label BEGINSWITH %@", name + ", "), NSPredicate(format: "label BEGINSWITH %@", name + " by ")]
        }))
        XCTAssertTrue(cards.firstMatch.appears(within: 20), "no album cards")
        var seen = Set<String>(), idleSwipes = 0
        let most = Int(env["CORAL_TEST_MAX_ALBUMS"] ?? "") ?? .max   // fewer, for a quick playlist shot
        while idleSwipes < 3, seen.count < most {
            let next = cards.allElementsBoundByIndex.first { $0.exists && $0.isHittable && !seen.contains($0.label) }
            guard let card = next else {
                app.swipeUp(velocity: .slow)
                idleSwipes += 1
                continue
            }
            idleSwipes = 0
            seen.insert(card.label)
            card.tap()
            let back = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to '")).firstMatch
            XCTAssertTrue(back.appears(within: 10), "\(card.label) didn't open")
            _ = app.buttons.matching(NSPredicate(format: "label MATCHES %@", "^[0-9]+, .*")).firstMatch.appears(within: 10)
            mark("album \(seen.count)")
            tapBack()
            XCTAssertTrue(cards.firstMatch.appears(within: 10), "back didn't reach Albums")
        }
        print("NavigationPerfUITests: opened \(seen.count) albums")
        if let name = env["CORAL_TEST_PLAYLIST"] {
            tapButton("Playlists")
            tapWhenReady(app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", name + ", ")).firstMatch, name)
            let back = app.buttons.matching(NSPredicate(format: "label == 'Back' OR label BEGINSWITH 'Back to '")).firstMatch
            XCTAssertTrue(back.appears(within: 10), "no playlist page")
            settledShot("playlist")
        }
        mark("end")
    }
}
