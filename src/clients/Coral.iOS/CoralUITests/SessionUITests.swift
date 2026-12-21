import XCTest

/// A signed-in session: a lapsed access token is renewed with the refresh token, without signing out.
final class SessionUITests: CoralUITestCase {
    /// The tests start in a password session (the debug session has no refresh token).
    override class var startsOnSignIn: Bool { true }

    private var session: TestLibrary.PasswordSession?

    /// A password session made through the API, with its access token marked lapsed (-uitest-stale-token). Typing the
    /// password in is what SignInUITests checks.
    override func prepareLaunch() {
        guard let server = env["CORAL_TEST_SERVER"], let session = TestLibrary.passwordSession(env) else { return }
        self.session = session
        app.launchArguments += ["-uitest-stale-token"]
        app.launchEnvironment["CORAL_UITEST_SESSION_SERVER"] = server
        app.launchEnvironment["CORAL_UITEST_SESSION_USER"] = session.user
        app.launchEnvironment["CORAL_UITEST_SESSION_TOKEN"] = session.access
        app.launchEnvironment["CORAL_UITEST_SESSION_REFRESH"] = session.refresh
    }

    func testStaleTokenRefreshes() throws {
        guard session != nil else { throw XCTSkip("Needs CORAL_TEST_PASSWORD. The test server has no password.") }
        // Refreshed: the library loads with the new token. Signed out: waitForHub fails on the sign-in screen.
        waitForHub()
        XCTAssertFalse(app.textFields["server"].exists, "signed out instead of refreshing")
        shot("refresh-hub")
    }
}
