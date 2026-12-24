import XCTest

/// Signing in: the sign-in screen, a wrong password, a local sign-in. A refreshed token: SessionUITests.
final class SignInUITests: CoralUITestCase {
    /// These tests are about signing in.
    override class var startsOnSignIn: Bool { true }

    /// Measures XCTest's own per-test overhead (launch and teardown) with nothing in between.
    func testLaunchOnly() {
        XCTAssertTrue(app.wait(for: .runningForeground, timeout: 10))
    }

    private var card: XCUIElement { app.descendants(matching: .any)["signin-available"].firstMatch }
    private var withoutPassword: XCUIElement { app.buttons["Sign in without a password"] }

    /// Types the test server's address. The server lets this device in without a password, so the card comes.
    private func enterServer(return: Bool = false) {
        let server = app.textFields["server"]
        XCTAssertTrue(server.appears(within: 10), "no sign-in screen")
        server.enter(env["CORAL_TEST_SERVER"] ?? "http://localhost:5032", in: app)
        if `return` { server.typeText("\n") }
        let shown = card.appears(within: 15)
        if !shown { shot("no-signin-card"); print(app.debugDescription) }
        XCTAssertTrue(shown, "no Sign in available card after the server's address")
    }

    /// Presses Sign in on the card and waits for Home.
    private func signInFromCard() {
        tapWhenReady(app.buttons["Sign in"], "Sign in")
        if !app.buttons["Account"].appears(within: 60) {
            shot("signin-local-failed")
            let error = app.staticTexts["signin-error"]
            XCTFail("hub did not appear" + (error.exists ? "; the app says: \(error.label)" : ""))
        }
        waitForHub()
    }

    func testWrongPasswordShowsError() {
        enterServer()
        useUsernameAndPassword()
        app.textFields["username"].enter("tester", in: app)
        typePassword("nope")
        tapWhenReady(app.buttons["Sign in"], "Sign in")
        let error = app.staticTexts["Username or password is incorrect"]
        XCTAssertTrue(error.appears(within: 10), "no error after a wrong password")
        // The keyboard closes and the large header comes back: a tap while the button still moves is lost.
        settle()
        shot("00-signin-error")
        tapWhenReady(withoutPassword, "Sign in without a password")
        XCTAssertTrue(card.appears(within: 5), "the card didn't come back")
        XCTAssertTrue(error.disappears(within: 5), "the password's error stayed over the card")
        shot("00-signin-error-gone")
    }

    /// A server on the local network signs in with only its address (POST /api/Auth/local), like web and desktop.
    func testLocalSignIn() {
        enterServer()
        XCTAssertTrue(app.textFields["username"].disappears(within: 5), "Username stayed beside the card")
        shot("00-signin-local")
        signInFromCard()
        shot("01-signed-in-local")
    }

    /// The return key moves the cursor to Username before the server has answered. The card still comes.
    func testReturnKeyStillShowsTheCard() {
        enterServer(return: true)
        XCTAssertTrue(app.keyboards.firstMatch.disappears(within: 5), "the keyboard stayed up over the card")
        XCTAssertTrue(app.buttons["Sign in"].isEnabled, "Sign in is off with the card showing")
        shot("00-signin-return")
    }

    func testUsernameAndPasswordInstead() {
        enterServer()
        useUsernameAndPassword()
        let username = app.textFields["username"], password = app.secureTextFields["password"]
        XCTAssertTrue(app.keyboards.firstMatch.appears(within: 5), "no cursor in Username")
        username.typeText("tester")
        XCTAssertEqual(username.value as? String, "tester", "the cursor wasn't in Username")
        // Shown, the field's value is the password itself.
        tapWhenReady(app.buttons["Show password"], "Show password")
        typePassword("secret")
        XCTAssertEqual(password.value as? String, "secret")
        shot("00-signin-fields")

        tapWhenReady(withoutPassword, "Sign in without a password")
        XCTAssertTrue(card.appears(within: 5), "the card didn't come back")
        XCTAssertTrue(app.keyboards.firstMatch.disappears(within: 5), "the keyboard stayed up over the card")
        useUsernameAndPassword()
        XCTAssertNotEqual(password.value as? String, "secret", "the password was kept")
        XCTAssertFalse(app.buttons["Sign in"].isEnabled, "Sign in is on without a password")
    }

    /// From the card, a changed address brings the fields back.
    func testNewAddressBringsTheFieldsBack() {
        enterServer()
        app.textFields["server"].typeText("1")
        XCTAssertTrue(app.textFields["username"].appears(within: 5), "no fields for the new address")
        XCTAssertFalse(card.exists, "the card stayed for the new address")
        XCTAssertFalse(app.buttons["Sign in"].isEnabled, "Sign in is on before the new server answered")
    }

    /// After Sign out the app waits for the user, although the server would let it in.
    func testSignOutStaysSignedOut() {
        enterServer()
        signInFromCard()
        let signOut = app.buttons["Sign out"].firstMatch
        tap(app.buttons["Account"].firstMatch, opens: signOut, "Account")
        settle()
        scrollTo(signOut)
        tapWhenReady(signOut, "Sign out")
        XCTAssertTrue(card.appears(within: 15), "no card after Sign out")
        // Using the screen goes on working: nothing is signing in behind it.
        useUsernameAndPassword()
        tapWhenReady(withoutPassword, "Sign in without a password")
        XCTAssertTrue(card.appears(within: 5), "the card didn't come back")
        XCTAssertTrue(app.buttons["Sign in"].isEnabled, "Sign in is busy with nobody pressing it")
        XCTAssertFalse(app.buttons["Account"].exists, "signed in by itself after Sign out")
        shot("02-signed-out")
    }
}
