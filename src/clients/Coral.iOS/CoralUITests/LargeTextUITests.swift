import XCTest

/// The largest text size: what was cut off or out of reach stays reachable.
final class LargeTextUITests: CoralUITestCase {
    override func prepareLaunch() {
        app.launchArguments += ["-UIPreferredContentSizeCategoryName", "UICTContentSizeCategoryAccessibilityXXXL"]
    }

    /// Opens the album from search. openAlbum waits for a track row, which is below the screen at this size.
    private func openTheAlbum() throws -> String {
        let name = try albumToPlay()
        tap(searchAlbum(name), opens: app.buttons["Play \(name)"].firstMatch, "\(name) in search")
        settle()
        // The card of an earlier run's playback ("… went offline") covers the page until it is swiped away.
        let card = app.descendants(matching: .any).matching(NSPredicate(format: "label CONTAINS 'went offline'")).firstMatch
        if card.exists { card.swipeRight(); XCTAssertTrue(card.disappears(within: 5), "the went offline card stayed") }
        return name
    }

    /// Short drags that don't fling: scrollTo's swipe goes past a button between two tall rows.
    private func dragTo(_ element: XCUIElement) -> Bool {
        for _ in 0..<10 where !(element.exists && element.isHittable) {
            app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.7))
                .press(forDuration: 0.05, thenDragTo: app.coordinate(withNormalizedOffset: CGVector(dx: 0.5, dy: 0.55)), withVelocity: 300, thenHoldForDuration: 0.3)
        }
        return element.exists && element.isHittable
    }

    func testDownloadSheet() throws {
        signIn()
        let name = try openTheAlbum()
        let circle = app.buttons["Download \(name)"].firstMatch
        XCTAssertTrue(dragTo(circle), "no download circle")
        let confirm = app.buttons["download-confirm"]
        tap(circle, opens: confirm, "the download circle")
        settledShot("large-download-sheet")
        tapWhenReady(confirm, "Download in the quality sheet")
        XCTAssertTrue(confirm.disappears(within: 10), "the quality sheet stayed open")
        XCTAssertTrue(circle.disappears(within: 20), "the download didn't start")
        // With the title in the bar, back is only its chevron.
        let back = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Back to '")).firstMatch
        app.swipeUp()
        XCTAssertTrue(waitUntil(timeout: 5) { back.frame.width < 60 }, "back still has its label")
        XCTAssertGreaterThanOrEqual(back.frame.width, 44, "back is too narrow to tap")
    }

    func testMoreOptionsScrollsAndClosesBelow() throws {
        signIn()
        let name = try openTheAlbum()
        let play = app.buttons["Play \(name)"].firstMatch
        XCTAssertTrue(dragTo(play), "no Play")
        tapWhenReady(play, "Play")
        openNowPlaying()
        let more = app.buttons["np-more"].firstMatch, equalizer = app.buttons.matching(NSPredicate(format: "label BEGINSWITH 'Equalizer'")).firstMatch
        tap(more, opens: equalizer, "More options")
        settledShot("large-more-options")
        XCTAssertTrue(dragTo(equalizer), "Equalizer can't be reached")
        // The dimmed page beside the menu closes it. No element of its own is there to tap.
        app.coordinate(withNormalizedOffset: CGVector(dx: 0.05, dy: 0.9)).tap()
        XCTAssertTrue(equalizer.disappears(within: 5), "a tap beside the menu didn't close it")
        // Add to playlist has its title.
        let add = app.buttons["Add to playlist"].firstMatch
        tap(more, opens: add, "More options")
        settle()
        tapWhenReady(add, "Add to playlist")
        XCTAssertTrue(app.staticTexts["Add to playlist"].firstMatch.appears(within: 10), "the sheet has no title")
        settledShot("large-add-to-playlist")
    }
}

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
