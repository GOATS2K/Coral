import XCTest

/// Signing in: the sign-in screen, a wrong password, a refreshed token.
final class SignInUITests: CoralUITestCase {
    /// Measures XCTest's own per-test overhead (launch and teardown) with nothing in between.
    func testLaunchOnly() {
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
    }

    func testWrongPasswordShowsError() {
        let server = app.textFields["server"]
        XCTAssertTrue(server.appears(within: 10))
        server.tap(); server.typeText(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032")
        app.textFields["username"].tap(); app.textFields["username"].typeText("tester")
        typePassword("nope")
        app.buttons["Sign in"].tap()
        XCTAssertTrue(app.staticTexts["Username or password is incorrect"].appears(within: 10))
        shot("00-signin-error")
    }

    /// A server on the local network signs in with only its address (POST /api/Auth/local), like web and desktop.
    func testLocalSignIn() {
        let server = app.textFields["server"]
        XCTAssertTrue(server.appears(within: 10))
        server.enter(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032", in: app)
        let signInButton = app.buttons["Sign in"]
        // Sign in turns on once the app has asked the server (400 ms after typing stops).
        XCTAssertTrue(waitUntil(timeout: 15) { signInButton.isEnabled }, "Sign in stayed off with only the address")
        shot("00-signin-local")
        signInButton.tap()
        if !app.buttons["Account"].appears(within: 60) {
            shot("signin-local-failed")
            let error = app.staticTexts["signin-error"]
            XCTFail("hub did not appear" + (error.exists ? "; the app says: \(error.label)" : ""))
        }
        waitForHub()
        shot("01-signed-in-local")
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
