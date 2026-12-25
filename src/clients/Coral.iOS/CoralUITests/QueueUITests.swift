import XCTest

/// The queue: Play next and Undo, Previous from autoplay.
final class QueueUITests: CoralUITestCase {
    /// Play next confirms with a pill, and Undo takes the track back out.
    func testPlayNextUndo() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        app.buttons["Play \(albumName)"].firstMatch.tap()
        XCTAssertTrue(app.buttons["Pause \(albumName)"].firstMatch.appears(within: 10), "the album didn't start")
        // The album's last track (not a Sonically similar row, whose menu has no Play next).
        tapWhenReady(trackMenus.element(boundBy: 2), "the third track's menu")
        tapWhenReady(app.buttons["Play next"].firstMatch, "Play next in the track menu")
        XCTAssertTrue(app.staticTexts["Playing next"].appears(within: 3), "no Playing next pill")
        shot("pn-pill")
        app.buttons["Undo"].firstMatch.tap()
        XCTAssertTrue(app.staticTexts["Playing next"].disappears(within: 5), "the pill stayed after Undo")
        openNowPlaying()
        // Undo left Up next as the album: track 2 still follows track 1.
        let upNext = app.buttons.matching(NSPredicate(format: "label BEGINSWITH '2, '")).firstMatch
        XCTAssertTrue(upNext.appears(within: 5))
        shot("pn-undone")
    }

    /// Previous on the first autoplayed track goes back to the last queued one.
    func testPreviousFromAutoplayGoesToQueue() throws {
        signIn()
        let albumName = try albumToPlay()
        openAlbum(albumName)
        let infoLine = app.staticTexts.matching(NSPredicate(format: "label CONTAINS ' tracks'")).firstMatch
        XCTAssertTrue(infoLine.appears(within: 10), "no track count on the album page")
        let info = infoLine.label
        let count = Int(info.components(separatedBy: " tracks").first?.split(separator: " ").last ?? "") ?? 0
        XCTAssertGreaterThan(count, 0, "no track count in \(info)")
        app.buttons["Play \(albumName)"].firstMatch.tap()
        openNowPlaying()
        let title = app.staticTexts["np-title"].firstMatch
        XCTAssertTrue(title.appears(within: 10))
        // Autoplay sits under Up next, which lists the whole album: scroll down to it.
        let auto = app.buttons["Autoplay"].firstMatch
        scrollTo(auto, swipes: 6)
        XCTAssertTrue(auto.appears(within: 10), "no Autoplay switch")
        if auto.value as? String != "On" {
            auto.tap()
            XCTAssertTrue(waitUntil(timeout: 5) { auto.value as? String == "On" }, "Autoplay didn't turn on")
        }
        // Autoplay lines up its track once More like this has loaded.
        XCTAssertTrue(app.buttons.matching(identifier: "similar-row").firstMatch.appears(within: 20), "no More like this rows")
        // By the header: after a short scroll Next counts as hittable under it, and a tap on it hits the header.
        tapWhenReady(app.buttons["Back to the top"].firstMatch, "the header's Back to the top")
        settle()
        for _ in 0..<(count - 1) {
            let old = title.label
            app.buttons["np-next"].tap()
            XCTAssertTrue(waitForLabel(of: title, toLeave: old), "Next didn't change the track from \(old)")
        }
        let last = title.label
        app.buttons["np-next"].tap()
        XCTAssertTrue(waitForLabel(of: title, toLeave: last), "Next didn't move to the autoplayed track")
        let autoTitle = title.label
        app.buttons["Previous track"].firstMatch.tap()
        XCTAssertTrue(waitForLabel(of: title, toLeave: autoTitle), "Previous stayed on \(autoTitle)")
        settledShot("previous-from-autoplay")
        XCTAssertEqual(title.label, last, "Previous went to \(title.label)")
    }
}
