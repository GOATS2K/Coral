import XCTest

/// At the default size More options is lower than the screen, so a tap below it closes it.
final class MoreOptionsUITests: CoralUITestCase {
    func testATapBelowTheMenuClosesIt() throws {
        signIn()
        let name = try albumToPlay()
        openAlbum(name)
        tapWhenReady(app.buttons["Play \(name)"].firstMatch, "Play")
        openNowPlaying()
        // The menu's rows: Equalizer, then one for each artist.
        let equalizer = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Equalizer'")).firstMatch
        tap(app.buttons["np-more"].firstMatch, opens: equalizer, "More options")
        settle()
        let row = equalizer.frame
        XCTAssertLessThan(row.maxY, app.frame.height * 0.75, "the menu fills the screen")
        // Under the menu, in its column. The page has no element of its own there.
        app.coordinate(withNormalizedOffset: CGVector(dx: row.midX / app.frame.width, dy: 0.95)).tap()
        XCTAssertTrue(equalizer.disappears(within: 5), "a tap below the menu didn't close it")
    }
}
