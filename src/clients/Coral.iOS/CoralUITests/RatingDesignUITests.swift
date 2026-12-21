import XCTest

/// Task 324's design shots (Like and Dislike): each `RatingDesign` case in dark and light, and a More like this row's
/// menu with Like checked. Needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN, CORAL_DESIGN_ALBUM (an album whose first
/// track has recommendations) and CORAL_DESIGN_SHOTS (the folder for the PNGs). Skips without them. The playlist
/// cases also need CORAL_DESIGN_PLAYLIST.
@MainActor
final class RatingDesignUITests: XCTestCase {
    func testDesignShots() throws {
        let env = ProcessInfo.processInfo.environment
        guard let server = env["CORAL_TEST_SERVER"], let token = env["CORAL_TEST_DEBUG_TOKEN"],
              let album = env["CORAL_DESIGN_ALBUM"], let dir = env["CORAL_DESIGN_SHOTS"] else {
            throw XCTSkip("needs CORAL_TEST_SERVER, CORAL_TEST_DEBUG_TOKEN, CORAL_DESIGN_ALBUM and CORAL_DESIGN_SHOTS")
        }
        try FileManager.default.createDirectory(at: URL(fileURLWithPath: dir), withIntermediateDirectories: true)
        let cases = (env["CORAL_DESIGN_CASES"] ?? "unrated,liked,disliked,album,list,failed,menu").split(separator: ",").map(String.init)
        for theme in ["Dark", "Light"] {
            for c in cases {
                let app = XCUIApplication()
                app.launchArguments = ["-design-rating", c, "-theme", theme]
                app.launchEnvironment["CORAL_DEBUG_SERVER"] = server
                app.launchEnvironment["CORAL_DEBUG_TOKEN"] = token
                app.launchEnvironment["CORAL_DESIGN_ALBUM"] = album
                app.launchEnvironment["CORAL_DESIGN_PLAYLIST"] = env["CORAL_DESIGN_PLAYLIST"]
                app.launchEnvironment["MPV_AO"] = "null"
                app.launchEnvironment["CORAL_UITEST"] = "1"
                app.launch()
                if c.hasPrefix("playlist") {
                    // The playlist page, scrolled to More like this.
                    XCTAssertTrue(app.staticTexts["More like this"].appears(within: 20))
                    app.settle()
                    app.swipeUp()
                    app.settle()
                    if c == "playlist-menu" {
                        let liked = app.buttons.matching(NSPredicate(format: "label ENDSWITH ', Liked'")).firstMatch
                        XCTAssertTrue(liked.appears(within: 10), "no liked row")
                        let title = liked.label.components(separatedBy: ", ").first ?? ""
                        app.buttons["More options for \(title)"].firstMatch.tap()
                        XCTAssertTrue(app.buttons["Like"].firstMatch.appears(within: 5), "the row's menu didn't open")
                        app.settle()
                    }
                } else if !app.staticTexts["np-title"].appears(within: 20) {
                    XCTFail("Now playing did not open")
                } else if c == "menu" {
                    // The second More like this row was liked by the design case.
                    let liked = app.buttons.matching(NSPredicate(format: "label ENDSWITH ', Liked'")).firstMatch
                    XCTAssertTrue(liked.appears(within: 10), "no liked row")
                    app.settle()
                    let title = liked.label.components(separatedBy: ", ").first ?? ""
                    app.buttons["More options for \(title)"].firstMatch.tap()
                    XCTAssertTrue(app.buttons["Like"].firstMatch.appears(within: 5), "the row's menu didn't open")
                    app.settle()
                } else {
                    // What the case shows last: the rated rows, the failed notice, or the rate buttons.
                    let ready: XCUIElement
                    switch c {
                    case "list": ready = app.buttons.matching(NSPredicate(format: "label ENDSWITH ', Liked'")).firstMatch
                    case "failed": ready = app.staticTexts["Can’t save your rating. Try again."]
                    case "album": ready = app.staticTexts["np-title"]
                    default: ready = app.buttons["rate-like"]
                    }
                    XCTAssertTrue(ready.appears(within: 15), "\(c) didn't show")
                    app.settle()
                }
                let png = XCUIScreen.main.screenshot().pngRepresentation
                try png.write(to: URL(fileURLWithPath: dir).appendingPathComponent("\(c)-\(theme.lowercased()).png"))
                if c == "liked" || c == "list" {
                    // What VoiceOver reads: the rate buttons and the rows.
                    // Read from one snapshot: asking for each of the app's hundreds of elements took minutes.
                    var all: [XCUIElementSnapshot] = []
                    func walk(_ e: XCUIElementSnapshot) { all.append(e); e.children.forEach(walk) }
                    walk(try app.snapshot())
                    let lines = all
                        .filter { ["Like", "Dislike", "Rate this track"].contains($0.label) || $0.label.contains("Liked") || $0.label.contains("Disliked") }
                        .map { "\($0.elementType.rawValue) \($0.label) selected=\($0.isSelected)" }
                    try lines.joined(separator: "\n").write(to: URL(fileURLWithPath: dir).appendingPathComponent("\(c)-\(theme.lowercased())-a11y.txt"), atomically: true, encoding: .utf8)
                }
                app.terminate()
            }
        }
    }
}
