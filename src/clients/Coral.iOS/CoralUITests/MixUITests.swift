import XCTest

/// A mix's tracklist: its page, and the player going from tune to tune. Needs a mix with at least four tunes on the
/// server (POST /api/mixes makes one), and skips without it.
final class MixUITests: CoralUITestCase {
    private struct Tune { let name: String, start: Int }

    private func button(_ prefix: String) -> XCUIElement { app.buttons.matching(NSPredicate(format: "label BEGINSWITH %@", prefix)).firstMatch }
    private var title: XCUIElement { app.descendants(matching: .any)["np-title"].firstMatch }

    /// The first mix with four tunes that stand alone (no "w/"), and its title.
    private func mix() throws -> (title: String, tunes: [Tune]) {
        let list = try TestLibrary.get("/api/mixes", env) as? [String: Any]
        for summary in list?["mixes"] as? [[String: Any]] ?? [] {
            guard let id = summary["trackId"] as? String, let mix = try TestLibrary.get("/api/mixes/\(id)", env) as? [String: Any],
                  let title = (mix["track"] as? [String: Any])?["title"] as? String else { continue }
            let tunes = (mix["tunes"] as? [[String: Any]] ?? []).prefix(4)
            guard tunes.count == 4, !tunes.contains(where: { $0["over"] as? Bool == true }) else { continue }
            return (title, tunes.map { t in
                Tune(name: (t["track"] as? [String: Any])?["title"] as? String ?? t["title"] as? String ?? "ID - ID", start: t["start"] as? Int ?? 0)
            })
        }
        throw XCTSkip("Needs a mix with a tracklist.")
    }

    func testATuneOfAMix() throws {
        let mix = try mix()
        signIn()
        tapButton("Library")
        tapWhenReady(app.buttons["library-mixes"].firstMatch, "Mixes")
        tapWhenReady(app.buttons["More options for \(mix.title)"].firstMatch, "the mix's menu")
        tapWhenReady(app.buttons["Go to tracklist"].firstMatch, "Go to tracklist")
        let row = { (i: Int) in self.button("\(mix.tunes[i].name), ") }
        XCTAssertTrue(row(1).appears(within: 20), "the page doesn't list the tunes")
        // The mix isn't playing: a tap starts it at the tune.
        for _ in 0..<4 where !row(1).isHittable { app.swipeUp(velocity: .slow) }
        tapWhenReady(row(1), "the second tune")
        openNowPlaying()
        XCTAssertTrue(waitUntil { self.title.label == mix.tunes[1].name }, "the player shows \(title.label)")
        let seek = app.descendants(matching: .any)["Seek"].firstMatch
        XCTAssertTrue(waitUntil { (seek.value as? String).map { !$0.hasPrefix("0:00") } == true }, "it started at the beginning")
        settledShot("mix-player")
        tapWhenReady(app.buttons["Next track"].firstMatch, "Next")
        XCTAssertTrue(waitUntil { self.title.label == mix.tunes[2].name }, "Next: \(title.label)")
        // In the tune's first 3 seconds: the one before.
        tapWhenReady(app.buttons["Previous track"].firstMatch, "Previous")
        XCTAssertTrue(waitUntil { self.title.label == mix.tunes[1].name }, "Previous: \(title.label)")
        // The mix's name at the top leads back to its page.
        tapWhenReady(button("Playing from \(mix.title)"), "the mix's name")
        XCTAssertTrue(app.buttons["Pause \(mix.title)"].firstMatch.appears(within: 10), "the title doesn't open the mix's page")
        settledShot("mix-page-playing")
    }
}
