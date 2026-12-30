import XCTest

/// A signed-in session: a lapsed access token is renewed with the refresh token, without signing out.
final class SessionUITests: CoralUITestCase {
    /// The tests' password session (the debug session has no refresh token), with its access token marked lapsed
    /// (-uitest-stale-token). Typing the password in is what SignInUITests checks.
    override func prepareLaunch() {
        app.launchArguments += ["-uitest-stale-token"]
        startInPasswordSession()
    }

    func testStaleTokenRefreshes() throws {
        guard env["CORAL_TEST_PASSWORD"] != nil else { throw XCTSkip("Needs CORAL_TEST_PASSWORD. The test server has no password.") }
        // Refreshed: the library loads with the new token. Signed out: waitForHub fails on the sign-in screen.
        waitForHub()
        XCTAssertFalse(app.textFields["server"].exists, "signed out instead of refreshing")
        shot("refresh-hub")
    }
}
