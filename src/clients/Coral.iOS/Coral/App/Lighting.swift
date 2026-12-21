import SwiftUI
import UIKit

/// Which cover lights the screen, and the `Accent`s that show it.
///
/// The hub and Now playing are lit by what's playing; album, artist and collection pages light their tab with their
/// own cover. A change goes to `chrome` (tab bar, mini player, Now playing, sheets) and to the visible tab's `Accent`
/// only. Hidden tabs keep their colours, so a push or pop doesn't redraw them; a tab catches up when it is shown.
@MainActor @Observable
final class Lighting {
    let chrome = Accent()
    let tabs: [Section: Accent] = Dictionary(uniqueKeysWithValues: Section.allCases.map { ($0, Accent()) })

    @ObservationIgnored private(set) var visible: Section = .home
    /// The light source: the colours and cover that chrome and the visible tab show (once its colours are known).
    @ObservationIgnored private(set) var colors = CoverColors.none
    @ObservationIgnored private(set) var glow: URL?
    /// The cover each tab's open page asked for, so closing Now playing or coming back to the tab goes back to it.
    @ObservationIgnored private var pages: [Section: URL] = [:]
    #if DEBUG
    @ObservationIgnored private(set) var cache = CoverColorCache(limit: CacheStats.limit("CORAL_DEBUG_COLOR_LIMIT") ?? 256)
    #else
    @ObservationIgnored private(set) var cache = CoverColorCache()
    #endif
    /// Covers to colours. A test gives its own; the app reads the image.
    @ObservationIgnored var extract: @Sendable (URL) async -> CoverColors? = { url in
        guard let img = await ImageStore.shared.image(url) else { return nil }
        return await Task.detached(priority: .utility) { img.coverColors() }.value
    }

    /// A scrolled More like this tap settles the accent over 600 ms, cubic-bezier(.2,.8,.2,1), in place of
    /// the usual 400 ms. Set by the tap; used by the next change only.
    @ObservationIgnored var nextChange: Animation?

    /// What the screen shows changed: the tab, whether it is at its root, Now playing, or the playing cover.
    func update(tab: Section, atRoot: Bool, nowPlayingOpen: Bool, playing: URL?) {
        if tab != visible {
            visible = tab
            catchUp()
        }
        if atRoot { pages[tab] = nil }
        if nowPlayingOpen || atRoot {
            light(playing)
        } else if let page = pages[tab] {
            light(page)
        }
    }

    /// A library page in `section` lights its tab with its own cover. A page in a hidden tab (a reload, a favourite
    /// changed from Now playing) only saves its cover for when its tab is shown again.
    func lightPage(_ url: URL?, in section: Section) {
        pages[section] = url
        guard section == visible else { return }
        light(url)
    }

    func light(_ url: URL?) {
        guard url != glow else { return catchUp() }
        glow = url
        withAnimation(.easeInOut(duration: 1.2)) { each { $0.set(glow: url) } }
        guard let url else { return apply(.none) }
        if let c = cache.colors(for: url) { return apply(c) }
        Task {
            guard let c = await extract(url) else { return }
            cache.set(c, for: url)
            #if DEBUG
            CacheStats.coverColors = cache.count
            #endif
            if glow == url { apply(c) }
        }
    }

    /// The tab coming on screen takes the current colours, with the usual animation.
    private func catchUp() {
        let tab = tabs[visible]!
        guard tab.glow != glow || tab.colors != colors else { return }
        withAnimation(.easeInOut(duration: 1.2)) { tab.set(glow: glow) }
        withAnimation(Self.colorChange) { tab.set(colors: colors) }
    }

    private func apply(_ c: CoverColors) {
        TrackTiming.mark("accent apply")
        // A track change: the accent (Pause, seek fill and knob, playing rows) settles over 400 ms, ease-in-out.
        let a = nextChange ?? Self.colorChange
        nextChange = nil
        colors = c
        withAnimation(a) { each { $0.set(colors: c) } }
    }

    private static var colorChange: Animation { .easeInOut(duration: UIAccessibility.isReduceMotionEnabled ? 0.2 : 0.4) }

    /// Chrome and the visible tab.
    private func each(_ body: (Accent) -> Void) {
        body(chrome)
        body(tabs[visible]!)
    }
}
