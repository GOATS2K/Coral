import XCTest

/// The waits and element helpers every UI test uses (CoralUITestCase and the tests that run without it): polling every 0.1 s,
/// settle() before a screenshot, scrolling to an element, and typing into a field.

/// Waits until `condition` is true, checking it every 0.1 s (and returning as soon as it holds), at most `timeout`.
/// XCTest's own predicate expectations check about once a second, which made each wait last a second or more.
/// It gives up only after a check that began past the deadline. On a slow machine one check can outlast the whole
/// timeout (CI: 9.5 s for one query), and what it missed at its start can be there by its end.
@discardableResult
func waitUntil(timeout: TimeInterval = 10, _ condition: () -> Bool) -> Bool {
    let deadline = Date().addingTimeInterval(timeout)
    while true {
        let last = Date() >= deadline
        if condition() { return true }
        if last { return false }
        // The poll interval: the run loop keeps running meanwhile.
        RunLoop.current.run(until: Date().addingTimeInterval(0.1))
    }
}

extension XCUIApplication {
    /// Closes the Play on sheet with a swipe down on its title. True once it's gone.
    @discardableResult
    func closePlayOn() -> Bool {
        let title = staticTexts["play-on-title"]
        guard title.appears(within: 3) else { return true }
        title.swipeDown()
        return title.disappears(within: 5)
    }

    /// Waits until no cover is loading (the app's UITestProbe) and nothing on screen moves: two snapshots of the
    /// element frames in a row are the same (scrolling, a sheet or a page sliding in). Logs and goes on, with what
    /// moved, if the screen still moves after `timeout`:
    /// the screenshots it is for are only looked at.
    func settle(timeout: TimeInterval = 10) {
        var last: [Placed]?, previous: [Placed] = [], loading = "?"
        let still = waitUntil(timeout: timeout) {
            let (now, covers) = self.placed()
            loading = covers ?? "no probe"
            if let covers, covers != "0" { last = nil; return false }
            defer { previous = last ?? []; last = now }
            return now == last
        }
        if !still {
            let moving = zip(previous, last ?? []).filter { $0 != $1 }.prefix(3).map { "\($0.1)" }
            print("settle: still moving after \(timeout) s (covers loading: \(loading)): \(moving)")
        }
    }

    /// An element and where it is, for settle().
    struct Placed: Equatable, CustomStringConvertible {
        let type: XCUIElement.ElementType, id: String, label: String, frame: CGRect
        var description: String { "\(type.rawValue) \(id) '\(label)' \(frame)" }
    }

    /// One snapshot: where everything is, and the probe's count of covers loading (nil without the probe).
    private func placed() -> ([Placed], String?) {
        guard let root = try? snapshot() else { return ([], nil) }
        var out: [Placed] = [], covers: String?
        func walk(_ e: XCUIElementSnapshot) {
            if e.identifier == "uitest-covers" { covers = e.value as? String; return }
            // Left out: text (the playback time changes every second) and the playing track's bars, which move all
            // the time while it plays.
            if e.elementType != .staticText, e.label != "Playing" {
                out.append(Placed(type: e.elementType, id: e.identifier, label: e.label, frame: e.frame))
            }
            e.children.forEach(walk)
        }
        walk(root)
        return (out, covers)
    }

    /// Swipes the screen (up by default) until the element can be tapped, at most `swipes` times.
    @discardableResult
    func scrollTo(_ element: XCUIElement, up: Bool = true, swipes: Int = 6) -> Bool {
        for _ in 0..<swipes {
            if element.exists, element.isHittable { return true }
            if up { swipeUp() } else { swipeDown() }
            settle(timeout: 3)
        }
        return element.exists && element.isHittable
    }
}

extension String { func repeated(_ n: Int) -> String { String(repeating: self, count: n) } }

extension XCUIElement {
    /// Waits until the element exists, checking every 0.1 s. XCTest's waitForExistence checks first after about a
    /// second, so it took a second even for an element that was already there.
    @discardableResult
    func appears(within timeout: TimeInterval) -> Bool { waitUntil(timeout: timeout) { exists } }

    /// Waits until the element is gone, checking every 0.1 s (see appears).
    @discardableResult
    func disappears(within timeout: TimeInterval) -> Bool { waitUntil(timeout: timeout) { !exists } }

    /// Focuses the field, waits for the keyboard (keys typed before it's up are dropped: CI typed "e Album" for
    /// "CI Fixture Album"), replaces the text and waits until the field shows it, retyping up to twice. On a slow
    /// simulator the text shows some time after typeText returns, so one read right away can miss it.
    func enter(_ text: String, in app: XCUIApplication) {
        for attempt in 0..<3 {
            if attempt == 0 {
                tap()
            } else {
                // The field may have text now. A tap in the middle can put the caret inside it (a centred field), and delete
                // only removes what is before the caret: CI got "UI test 3584635846" for "UI test 35846".
                coordinate(withNormalizedOffset: CGVector(dx: 0.95, dy: 0.5)).tap()
            }
            _ = app.keyboards.firstMatch.appears(within: 5)
            clearAndType(text)
            if waitUntil(timeout: 5, { value as? String == text }) { return }
        }
        XCTFail("the field reads \(value ?? "nothing") instead of \(text)")
    }

    /// Replaces the field's text (the search field keeps the last query).
    func clearAndType(_ text: String) {
        if let v = value as? String, !v.isEmpty, v != placeholderValue {
            typeText(String(repeating: XCUIKeyboardKey.delete.rawValue, count: v.count))
        }
        typeText(text)
    }
}
