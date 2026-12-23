import XCTest

/// Settings: About and renaming this device.
final class SettingsUITests: CoralUITestCase {
    /// Settings › About: the App and Server rows show "0.2.0 · <commit> · <date>". Then the same session pointed
    /// at a port with nothing on it: the Server row reads Offline. Needs a debug session.
    func testAboutShowsVersions() throws {
        guard env["CORAL_TEST_DEBUG_TOKEN"] != nil, env["CORAL_TEST_SERVER"] != nil else { throw XCTSkip("needs a debug session") }
        let row = { (title: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", title + ", ")).firstMatch }
        func openAbout() {
            tapButton("Account", timeout: 20)
            app.swipeUp()
            XCTAssertTrue(row("App").appears(within: 10), "no App row in About")
        }
        try debugLaunch(offline: false)
        openAbout()
        let version = NSPredicate(format: "label MATCHES %@", "Server, [0-9]+\\.[0-9]+\\.[0-9]+( · [0-9a-f]{7} · [0-9]{1,2} [A-Z][a-z]{2} [0-9]{4})?")
        wait(for: [expectation(for: version, evaluatedWith: row("Server"))], timeout: 15)
        XCTAssertTrue(row("App").label.range(of: "^App, [0-9]+\\.[0-9]+\\.[0-9]+", options: .regularExpression) != nil, row("App").label)
        shot("about")

        // Nothing listens on this port.
        app.terminate()
        app.launchEnvironment["CORAL_DEBUG_SERVER"] = env["CORAL_TEST_DEAD_SERVER"] ?? "http://127.0.0.1:9"
        app.launch()
        openAbout()
        wait(for: [expectation(for: NSPredicate(format: "label == 'Server, Offline'"), evaluatedWith: row("Server"))], timeout: 40)
        shot("about-offline")
    }

    /// Settings › Music folders loads the server's folders, each with its line: "Checked …", "Never checked" or a
    /// scan's. With an older server that sends no scan states, the page still loads. Needs a debug session.
    func testMusicFoldersLoad() throws {
        guard env["CORAL_TEST_DEBUG_TOKEN"] != nil, env["CORAL_TEST_SERVER"] != nil else { throw XCTSkip("needs a debug session") }
        try debugLaunch(offline: false)
        tapButton("Account", timeout: 20)
        let folders = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "Music folders")).firstMatch
        if !folders.appears(within: 10) { app.swipeUp() }
        tapWhenReady(folders, "Music folders in Settings")
        let line = NSPredicate(format: "label MATCHES %@", ".*(Checked .* ago|Never checked|Waiting to scan|Scanning).*")
        XCTAssertTrue(app.descendants(matching: .any).matching(line).firstMatch.appears(within: 15), "no folder rows in Music folders")
        shot("music-folders")
    }

    /// This iPhone's row in Sessions opens Rename; the new name shows in Sessions. Ends by
    /// clearing the name, which goes back to the one it signed in with.
    func testRenameDevice() {
        if let theme = env["CORAL_TEST_THEME"] {
            app.terminate(); app.launchArguments = ["-uitest-reset", "-theme", theme]; app.launch()
        }
        signIn()
        tapButton("Account")
        let any = { (p: String) in self.app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", p)).firstMatch }
        XCTAssertTrue(any("Sessions").appears(within: 10))
        any("Sessions").tap()
        let mine = app.buttons.matching(NSPredicate(format: "label ENDSWITH ', iOS app, now. Rename'")).firstMatch
        XCTAssertTrue(mine.appears(within: 10), "no This iPhone row to rename")
        mine.tap()
        let field = app.textFields["Name"]
        XCTAssertTrue(field.appears(within: 5))
        shot("rename-device")
        app.buttons["Clear"].tap()
        field.typeText("Kitchen iPhone")
        app.buttons["Save"].tap()
        let renamed = app.buttons["Kitchen iPhone, iOS app, now. Rename"]
        XCTAssertTrue(renamed.appears(within: 10), "Sessions doesn't show the new name")
        shot("rename-device-sessions")
        renamed.tap()
        XCTAssertTrue(app.buttons["Clear"].appears(within: 5))
        app.buttons["Clear"].tap()
        app.buttons["Save"].tap()
        XCTAssertTrue(mine.appears(within: 10))
        XCTAssertFalse(renamed.exists, "clearing the name didn't restore it")
    }
}
