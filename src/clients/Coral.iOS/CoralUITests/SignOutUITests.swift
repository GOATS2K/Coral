import XCTest

/// Signing out: the music stops, the downloads and the listening history go, and the next session stays signed in
/// (tasks 488 and 504).
final class SignOutUITests: CoralUITestCase {
    /// Signs in with only the address, as a user does: the app keeps its device id, and no password sheet comes up.
    override class var startsOnSignIn: Bool { true }

    private func signInLocally() {
        let server = app.textFields["server"], button = app.buttons["Sign in"]
        XCTAssertTrue(server.appears(within: 10), "no sign-in page")
        let address = env["CORAL_TEST_SERVER"] ?? "http://localhost:5032"
        // After Sign out the page still has the address.
        if server.value as? String != address { server.enter(address, in: app) }
        // On once the server has answered. The form can change then (a card in place of the username and password), so
        // the button may still move.
        XCTAssertTrue(waitUntil(timeout: 15) { button.exists && button.isEnabled }, "Sign in stayed off with only the address")
        settle()
        tapWhenReady(button, "Sign in")
        XCTAssertTrue(app.buttons["Account"].firstMatch.appears(within: 60), "the hub didn't appear")
        XCTAssertTrue(server.disappears(within: 10), "the sign-in page stayed, or came back")
        waitForHub()
    }

    /// Whether the app plays (UITestProbe).
    private var audio: String { app.descendants(matching: .any)["uitest-audio"].firstMatch.value as? String ?? "no probe" }

    private func openSettings() -> XCUIElement {
        tapButton("Home")
        let signOut = app.buttons["Sign out"].firstMatch
        tap(app.buttons["Account"].firstMatch, opens: signOut, "Account on the hub")
        settle()
        scrollTo(signOut)
        return signOut
    }

    private func playAlbum(_ name: String) {
        openAlbum(name)
        tapWhenReady(pagePlay, "Play on the album page")
        openNowPlaying()
        let seek = app.otherElements["Seek"]
        XCTAssertTrue(waitUntil(timeout: 20) { seek.exists && !(seek.value as? String ?? "0:00 of").hasPrefix("0:00 of") }, "\(name) didn't play")
        XCTAssertEqual(audio, "playing")
        app.buttons["Close player"].tap()
        XCTAssertTrue(app.buttons["Close player"].disappears(within: 5), "Now playing stayed open")
    }

    /// Play, sign out, silence, sign in, play: still signed in. With no downloads, Sign out asks nothing.
    func testSignOutStopsTheMusic() throws {
        let first = try albumToPlay()
        signInLocally()
        playAlbum(first)
        tapBack()
        openSettings().tap()
        XCTAssertTrue(app.textFields["server"].appears(within: 5), "no sign-in page")
        XCTAssertTrue(waitUntil(timeout: 5) { audio == "silent" }, "the music plays on: \(audio)")
        settledShot("sign-out-page")

        signInLocally()
        XCTAssertFalse(app.buttons["Open now playing"].exists, "the mini player came back")
        XCTAssertEqual(audio, "silent")
        settledShot("sign-out-signed-in-again")
        let second = try TestLibrary.albumNames(env).first { n in n != first && n.allSatisfy { $0.isASCII && ($0.isLetter || $0 == " ") } }
        playAlbum(second ?? first)
        XCTAssertFalse(app.textFields["server"].exists, "signed out again")
        XCTAssertTrue(app.buttons["Open now playing"].exists, "no mini player")
    }

    /// The next user sees no artist and no search of the last one. Signing in again brings the artist back.
    func testTheNextUserSeesNoHistory() throws {
        let (user, password) = try TestLibrary.secondUser(env)
        let album = try TestLibrary.album(env)
        signInLocally()
        playAlbum(album.name)
        tapBack()
        tapButton("Home")
        scrollTo(app.staticTexts["Favourites"].firstMatch)
        XCTAssertTrue(favourite(album.artist).appears(within: 5), "\(album.artist) isn't in Favourites after a play")
        openSettings().tap()

        XCTAssertTrue(app.textFields["server"].appears(within: 5), "no sign-in page")
        useUsernameAndPassword()
        // The large header shrinks and the form moves up: a tap before that misses the field.
        settle()
        app.textFields["username"].enter(user, in: app)
        typePassword(password)
        tapWhenReady(app.buttons["Sign in"], "Sign in")
        // iOS asks to save the password a moment later, over the whole app.
        XCTAssertTrue(waitUntil(timeout: 30) { dismissSavePassword(); return app.buttons["Account"].firstMatch.exists }, "\(user) isn't signed in")
        waitForHub()
        scrollTo(app.staticTexts["Favourites"].firstMatch)
        XCTAssertTrue(app.staticTexts["Play a few albums. Artists you play often appear here."].appears(within: 5), "Favourites isn't empty")
        XCTAssertFalse(favourite(album.artist).exists, "\(user) sees \(album.artist)")
        settledShot("sign-out-next-user-home")
        dismissSavePassword()
        tapButton("Search")
        XCTAssertTrue(app.buttons["Cancel"].firstMatch.appears(within: 10), "no search page")
        XCTAssertFalse(app.buttons["Clear recent searches"].exists, "\(user) sees the last user's searches")
        settledShot("sign-out-next-user-search")
        // iOS's password question can still be going away and take the tap.
        let cancel = app.buttons["Cancel"].firstMatch
        tap(cancel, until: { !cancel.exists }, "Cancel on the search page")

        openSettings().tap()
        signInLocally()
        scrollTo(app.staticTexts["Favourites"].firstMatch)
        XCTAssertTrue(favourite(album.artist).appears(within: 15), "\(album.artist) didn't come back")
        settledShot("sign-out-first-user-again")
    }

    /// The artist in Home's Favourites. Without a cover its label starts with "No cover".
    private func favourite(_ artist: String) -> XCUIElement {
        app.buttons.matching(NSPredicate(format: "label IN %@", [artist, "No cover, \(artist)"])).firstMatch
    }

    /// With a download on the phone Sign out asks. Cancel keeps it; Sign out deletes it.
    func testSignOutAsksWithDownloads() throws {
        let album = try albumToPlay()
        signInLocally()
        openAlbum(album)
        let circle = app.buttons["Download \(album)"].firstMatch
        let confirm = app.buttons["download-confirm"]
        tap(circle, opens: confirm, "the download circle")
        settle()
        tapWhenReady(confirm, "Download in the quality sheet")
        XCTAssertTrue(app.buttons["Downloaded. Remove \(album) from this iPhone"].appears(within: 120), "\(album) didn't finish downloading")
        tapBack()

        let signOut = openSettings()
        let question = app.staticTexts.matching(NSPredicate(format: "label BEGINSWITH %@", "Signing out also removes ")).firstMatch, action = app.buttons["sheet-action"]
        tap(signOut, opens: question, "Sign out with a download")
        settledShot("sign-out-asks")
        tapWhenReady(app.buttons["Cancel"].firstMatch, "Cancel")
        XCTAssertTrue(question.disappears(within: 5), "the question stayed")
        let row = app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH 'Downloads'")).firstMatch
        XCTAssertTrue(row.label.contains("B"), "the download is gone after Cancel: \(row.label)")

        tap(signOut, opens: question, "Sign out with a download")
        settle()
        tapWhenReady(action, "Sign out in the question")
        XCTAssertTrue(app.textFields["server"].appears(within: 5), "no sign-in page")
        XCTAssertTrue(question.disappears(within: 5), "the question stayed over the sign-in page")
        settledShot("sign-out-page-after-question")
        signInLocally()
        _ = openSettings()
        XCTAssertEqual(row.label, "Downloads", "a download is still there")
    }
}
