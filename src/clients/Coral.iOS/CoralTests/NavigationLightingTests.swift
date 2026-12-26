import Observation
import Synchronization
import XCTest
@testable import Coral

/// Task 377: a push, a pop or a page's colour reaches only the visible tab. Each tab has its own stack and its own
/// accent, and the hidden tabs' objects don't change, so the views that read them aren't redrawn.
@MainActor
final class NavigationLightingTests: XCTestCase {
    private let playing = URL(string: "http://coral.test/playing.jpg")!
    private let cover = URL(string: "http://coral.test/cover.jpg")!
    private let other = URL(string: "http://coral.test/other.jpg")!

    /// A hue per cover, so each test can tell which cover a set of colours came from.
    private func lighting() -> Lighting {
        let l = Lighting()
        let hues = [playing: 10.0, cover: 200.0, other: 300.0]
        l.extract = { url in CoverColors(hue: hues[url] ?? 0, saturation: 0.5, meanLuminance: 0.4) }
        return l
    }

    private func hue(_ hue: Double) -> CoverColors { CoverColors(hue: hue, saturation: 0.5, meanLuminance: 0.4) }

    /// The fake extraction runs in a task: let it finish.
    private func settle() async { for _ in 0..<20 { await Task.yield() } }

    /// True when `read` (an observed property of `object`) is told about a change while `change` runs.
    private func changes(_ read: @escaping () -> Void, during change: () async -> Void) async -> Bool {
        let fired = Fired()
        withObservationTracking(read) { fired.value.store(true, ordering: .relaxed) }
        await change()
        return fired.value.load(ordering: .relaxed)
    }

    // MARK: Navigation

    func testPushOnOneTabLeavesTheOthers() async {
        let app = AppModel(store: nil)
        app.tab = .library
        let homeChanged = await changes({ _ = app.stacks[.home]!.routes }) {
            app.path.append(.artist("a1", "Artist"))
        }
        XCTAssertFalse(homeChanged, "a push on Artists reached Home's stack")
        XCTAssertEqual(app.stacks[.library]!.routes, [.artist("a1", "Artist")])
        XCTAssertEqual(app.stacks[.home]!.routes, [])
        app.tab = .home
        XCTAssertEqual(app.path, [], "app.path is the visible tab's stack")
        app.path.append(.album("b1"))
        XCTAssertEqual(app.stacks[.home]!.routes, [.album("b1")])
        XCTAssertEqual(app.stacks[.library]!.routes, [.artist("a1", "Artist")])
    }

    func testBackTitleReadsItsOwnTab() {
        let app = AppModel(store: nil)
        app.stacks[.library]!.routes = [.artist("a1", "Artist"), .discography("a1", "Artist")]
        app.stacks[.home]!.routes = [.recentlyAdded]
        app.tab = .home
        XCTAssertEqual(app.backTitle(.discography("a1", "Artist"), in: .library), "Artist")
        XCTAssertEqual(app.backTitle(.artist("a1", "Artist"), in: .library), "Library")
        XCTAssertEqual(app.backTitle(.recentlyAdded, in: .home), "Home")
    }

    // MARK: Lighting

    func testAtTheRootThePlayingCoverLightsChromeAndTheVisibleTab() async {
        let l = lighting()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.colors, hue(10))
        XCTAssertEqual(l.tabs[.home]!.colors, hue(10))
        XCTAssertEqual(l.tabs[.home]!.glow, playing)
        XCTAssertEqual(l.tabs[.library]!.colors, .none, "a hidden tab changed")
        XCTAssertNil(l.tabs[.library]!.glow)
    }

    func testAPageLeavesHiddenTabsAlone() async {
        let l = lighting()
        l.update(tab: .library, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        let artists = l.tabs[.library]!
        let hidden = await changes({ _ = artists.colors; _ = artists.glow; _ = artists.coral }) {
            l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
            l.lightPage(cover, in: .home)
            await settle()
            l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
            await settle()
        }
        XCTAssertFalse(hidden, "a push and pop on Home redrew Artists")
        XCTAssertEqual(artists.colors, hue(10))
    }

    func testAPageLightsItsTab() async {
        let l = lighting()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
        l.lightPage(cover, in: .home)
        await settle()
        XCTAssertEqual(l.chrome.colors, hue(200))
        XCTAssertEqual(l.tabs[.home]!.colors, hue(200))
        XCTAssertEqual(l.tabs[.home]!.glow, cover)
        // Back to the hub: the playing cover again.
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.tabs[.home]!.colors, hue(10))
    }

    func testAShownTabCatchesUp() async {
        let l = lighting()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
        l.lightPage(cover, in: .home)
        await settle()
        // Artists at its root: the playing cover.
        l.update(tab: .library, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.tabs[.library]!.colors, hue(10))
        XCTAssertEqual(l.chrome.colors, hue(10))
        XCTAssertEqual(l.tabs[.home]!.colors, hue(200), "the hidden Home tab lost its page's colours")
        // Back to Home, still on the page: its own cover lights the chrome again.
        l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.colors, hue(200))
        XCTAssertEqual(l.chrome.glow, cover)
    }

    func testClosingNowPlayingGoesBackToThePage() async {
        let l = lighting()
        l.update(tab: .playlists, atRoot: false, nowPlayingOpen: false, playing: playing)
        l.lightPage(cover, in: .playlists)
        await settle()
        l.update(tab: .playlists, atRoot: false, nowPlayingOpen: true, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.colors, hue(10))
        l.update(tab: .playlists, atRoot: false, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.colors, hue(200))
        XCTAssertEqual(l.tabs[.playlists]!.glow, cover)
    }

    func testAPushFromTheRootDoesNotGoBackToAnOldPage() async {
        let l = lighting()
        l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
        l.lightPage(other, in: .home)
        await settle()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        // A new push: the old page's cover isn't lit before the new page lights itself.
        l.update(tab: .home, atRoot: false, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.glow, playing)
    }

    func testAPageInAHiddenTabWaitsForItsTab() async {
        let l = lighting()
        // Albums has a page open, then Home is shown at its root.
        l.update(tab: .playlists, atRoot: false, nowPlayingOpen: false, playing: playing)
        l.lightPage(cover, in: .playlists)
        await settle()
        l.update(tab: .home, atRoot: true, nowPlayingOpen: false, playing: playing)
        await settle()
        // The hidden Albums page reloads (or a favourite changes): Home and the chrome keep the playing cover.
        let home = l.tabs[.home]!
        let changed = await changes({ _ = home.colors; _ = home.glow }) {
            l.lightPage(other, in: .playlists)
            await settle()
        }
        XCTAssertFalse(changed, "a page in a hidden tab relit the tab on screen")
        XCTAssertEqual(l.chrome.glow, playing)
        XCTAssertEqual(l.chrome.colors, hue(10))
        // Albums shown again: its page's latest cover lights it.
        l.update(tab: .playlists, atRoot: false, nowPlayingOpen: false, playing: playing)
        await settle()
        XCTAssertEqual(l.chrome.glow, other)
        XCTAssertEqual(l.tabs[.playlists]!.colors, hue(300))
    }

    func testSameColoursGiveTheSameColor() {
        let a = Accent()
        let first = a.coral
        a.set(colors: .none)
        XCTAssertEqual(a.coral, first, "an unchanged accent gave a new Color")
        a.set(colors: hue(200))
        XCTAssertNotEqual(a.coral, first)
    }
}

/// Set by an observation's change handler, which may run on any thread.
private final class Fired: Sendable {
    let value = Atomic<Bool>(false)
}
