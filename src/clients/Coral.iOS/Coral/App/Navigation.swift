import SwiftUI

/// One tab's navigation stack. Each tab has its own object, so a push or pop on one tab is seen only by the views
/// that read that tab's stack.
@MainActor @Observable
final class TabPath {
    var routes: [Route] = []
}

extension EnvironmentValues {
    /// The tab a view is in, set by the tab's stack, so its pages read their own stack.
    @Entry var tabSection: Section = .home
}

/// What is on screen: the tab, each tab's stack, and the sheets and notices over everything. Part of `AppModel`.
@MainActor @Observable
final class Navigation {
    /// The offline card's Downloads button: Settings opens straight onto its Downloads page.
    var settingsOpensDownloads = false
    /// The empty library's Add a music folder: Settings opens straight onto Music folders.
    var settingsOpensFolders = false
    /// The greyed-track notice and other short notices.
    var toast: Toast?
    /// An album or playlist page's art is behind the status bar (see HeroStatusBar).
    var heroStatusBar = false
    var queueNotice: QueueNotice?
    /// The offline info sheet is open.
    var offlineInfo = false
    /// New playlist and Add to playlist, presented over everything.
    var newPlaylist: NewPlaylistRequest?
    var addToPlaylist: Track?
    /// Track details (key, BPM, mood), from a track menu or Now playing's More options.
    var trackDetails: Track?
    /// A track's Download when New downloads is Ask: the quality sheet.
    var downloadTrack: Track?

    /// The tab bar's selection. Each library section keeps its own navigation stack.
    var tab: Section = .home { didSet { if tab != .search { lastTab = tab } } }
    private(set) var lastTab: Section = .home
    /// Each tab's navigation stack, search's too. The dictionary never changes, only the stacks in it.
    let stacks: [Section: TabPath] = Dictionary(uniqueKeysWithValues: Section.allCases.map { ($0, TabPath()) })
    /// The navigation stack of the visible tab (for actions: a view that shows a stack reads its own tab's).
    var path: [Route] {
        get { stacks[tab]!.routes }
        set { stacks[tab]!.routes = newValue }
    }

    /// Search is the tab bar's search tab; closing it goes back to the section you came from.
    var searchOpen: Bool {
        get { tab == .search }
        set { tab = newValue ? .search : lastTab }
    }
    var accountOpen = false
    var nowPlayingOpen = false

    /// Signed out: Home, with every page, sheet and notice closed.
    func reset() {
        for s in stacks.values { s.routes = [] }
        tab = .home
        accountOpen = false; settingsOpensDownloads = false; settingsOpensFolders = false; nowPlayingOpen = false; offlineInfo = false
        newPlaylist = nil; addToPlaylist = nil; trackDetails = nil; downloadTrack = nil
        toast = nil; queueNotice = nil
        heroStatusBar = false
    }
}

enum Route: Hashable {
    case album(String)
    case artist(String, String)
    case discography(String, String, filter: String = "All")
    case playlist
    case tracks
    case recentlyPlayed
    case recentlyAdded
    /// One of the user's playlists.
    case userPlaylist(String)
}

/// Tab bar sections: four library sections and search.
enum Section: Int, CaseIterable, Hashable {
    case home, artists, albums, playlists, search

    static let library: [Section] = [.home, .artists, .albums, .playlists]

    var title: String {
        switch self {
        case .home: "Home"
        case .artists: "Artists"
        case .albums: "Albums"
        case .playlists: "Playlists"
        case .search: "Search"
        }
    }

    /// Outline icon in the asset catalog; "-on" is the selected weight.
    var tabImage: String { "tab-\(String(describing: self))" }

    var symbol: String {
        switch self {
        case .home: "house"
        case .artists: "person"
        case .albums: "square.stack"
        case .playlists: "music.note.list"
        case .search: "magnifyingglass"
        }
    }
}
