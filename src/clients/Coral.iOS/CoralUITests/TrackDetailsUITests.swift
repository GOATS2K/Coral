import XCTest

/// Track details from a track's menu: the File section.
final class TrackDetailsUITests: CoralUITestCase {
    private func row(_ label: String) -> XCUIElement {
        app.descendants(matching: .any).matching(NSPredicate(format: "label BEGINSWITH %@", "\(label), ")).firstMatch
    }

    private func openDetails() {
        tapWhenReady(trackMenus.firstMatch, "a track's menu")
        tapWhenReady(app.buttons["Track details"].firstMatch, "Track details")
        XCTAssertTrue(app.staticTexts["Mood"].firstMatch.appears(within: 10), "Track details didn't open")
    }

    func testFileSection() throws {
        signIn()
        openAlbum(try albumToPlay())
        openDetails()
        // Size and Filename come from the server.
        let format = row("Format"), size = row("Size"), name = row("Filename")
        XCTAssertTrue(name.appears(within: 10), "no Filename")
        XCTAssertTrue(format.label.contains(" · Loss"), format.label)
        XCTAssertTrue(size.label.hasSuffix(" MB"), size.label)
        XCTAssertTrue(scrollTo(name), "Filename can't be reached")
        settledShot("track-details-file")
    }
}
