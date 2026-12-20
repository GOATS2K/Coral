import XCTest

/// Signing in: the sign-in screen, a wrong password, a refreshed token.
final class SignInUITests: CoralUITestCase {
    /// Measures XCTest's own per-test overhead (launch and teardown) with nothing in between.
    func testLaunchOnly() {
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
    }

    func testWrongPasswordShowsError() {
        let server = app.textFields["server"]
        XCTAssertTrue(server.waitForExistence(timeout: 10))
        server.tap(); server.typeText(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032")
        app.textFields["username"].tap(); app.textFields["username"].typeText("tester")
        typePassword("nope")
        app.buttons["Sign in"].tap()
        XCTAssertTrue(app.staticTexts["Username or password is incorrect"].waitForExistence(timeout: 10))
        shot("00-signin-error")
    }

    /// A lapsed access token is renewed with the refresh token, without signing out.
    func testStaleTokenRefreshes() throws {
        // The debug session has no refresh token: this needs a session signed in with a password.
        guard env["CORAL_TEST_PASSWORD"] != nil else { throw XCTSkip("Needs CORAL_TEST_PASSWORD. The test server has no password.") }
        signIn()
        app.terminate()
        app.launchArguments = ["-uitest-stale-token"]
        app.launch()
        // Refreshed: the library loads with the new token. Signed out: waitForHub fails on the sign-in screen.
        waitForHub()
        XCTAssertFalse(app.textFields["server"].exists, "signed out instead of refreshing")
        shot("refresh-hub")
    }
}
