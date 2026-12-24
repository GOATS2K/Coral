import XCTest
@testable import Coral

/// When the server answers that no password is needed, the card replaces the fields unless the user typed in them.
final class SignInFieldsTests: XCTestCase {
    private func typed(_ username: String, saved: String = "", password: String = "") -> Bool {
        SignInView.typed(username: username, savedUsername: saved, password: password)
    }

    func testEmptyFieldsGiveWay() { XCTAssertFalse(typed("")) }
    func testASavedUsernameGivesWay() { XCTAssertFalse(typed("tester", saved: "tester")) }
    func testAClearedUsernameGivesWay() { XCTAssertFalse(typed("", saved: "tester")) }
    func testATypedUsernameStays() { XCTAssertTrue(typed("tes")) }
    func testAChangedUsernameStays() { XCTAssertTrue(typed("other", saved: "tester")) }
    func testATypedPasswordStays() { XCTAssertTrue(typed("tester", saved: "tester", password: "s")) }
}
