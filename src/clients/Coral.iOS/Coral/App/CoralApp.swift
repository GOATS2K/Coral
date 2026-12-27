import SwiftUI
import UIKit

@main
struct CoralApp: App {
    /// iOS hands the download session's events to the app delegate.
    @UIApplicationDelegateAdaptor(AppDelegate.self) private var delegate
    @State private var app = AppModel()
    @State private var player: Player
    @State private var remote: RemoteControl
    @State private var lighting = Lighting()
    @Environment(\.scenePhase) private var scenePhase

    init() {
        #if DEBUG
        MainThreadMeter.startIfAsked()
        // Every UI test starts with Autoplay on, as a new install does (AppModel resets the rest). Here, because
        // Player reads it when it is made. The unit tests run in the app and leave their value behind.
        if CommandLine.arguments.contains("-uitest-reset") { UserDefaults.standard.removeObject(forKey: "autoplay") }
        #endif
        let player = Player()
        let remote = RemoteControl(player: player)
        _player = State(initialValue: player)
        _remote = State(initialValue: remote)
    }

    var body: some Scene {
        WindowGroup {
            #if DEBUG
            if let design = TrackDetailsDesign.launched { design } else { root }
            #else
            root
            #endif
        }
    }

    private var root: some View {
        RootView()
            .environment(app)
            .environment(player)
            .environment(lighting)
            .environment(lighting.chrome)
            .environment(remote)
            .onAppear {
                player.app = app; remote.app = app; app.reachability.remote = remote; app.remote = remote; app.player = player
                #if DEBUG
                UITestProbe.install(player)
                let args = CommandLine.arguments
                if args.contains("-uitest-live-demo") || args.contains("-uitest-live-waiting") || args.contains("-uitest-live-stale") {
                    app.downloads.liveDemo(waiting: args.contains("-uitest-live-waiting"), stale: args.contains("-uitest-live-stale"))
                }
                #endif
            }
            // The Live Activity's Downloads (coral://downloads): Settings › Downloads.
            .onOpenURL { url in
                guard url.scheme == "coral", url.host == "downloads", app.api != nil else { return }
                app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true
            }
            // Play on: on the playback hub while signed in.
            .task(id: app.api.map(ObjectIdentifier.init)) {
                if let api = app.api { remote.connect(api: api) } else { remote.disconnect() }
            }
            .onChange(of: scenePhase) { _, phase in
                guard phase == .active else { return }
                remote.foreground()
                // The library may have changed while the app was away (new albums, a rescan's regrouping).
                Task { await app.loadLibrary() }
            }
    }
}

struct RootView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Lighting.self) private var lighting
    @Environment(RemoteControl.self) private var remote
    @State private var screenH: CGFloat = 1000

    var body: some View {
        @Bindable var nav = app.nav
        ZStack(alignment: .bottom) {
            Theme.ground.ignoresSafeArea()
                .onGeometryChange(for: CGFloat.self) { $0.size.height } action: { screenH = $0 }
            if app.api == nil {
                // Signed in, each tab draws its own copy (the tab view's background is opaque).
                DotGrid()
                CoverGlow()
            }
            if app.api == nil {
                SignInView().transition(.opacity)
            } else if app.restored {
                // Signed in, the tabs wait for the saved library (a few ms after launch), so an empty Home never
                // shows first. Until then only the ground is drawn, the launch screen's colour.
                TabView(selection: $nav.tab) {
                    ForEach(Section.bar, id: \.self) { s in
                        // Outline icons, a touch heavier when selected.
                        Tab(s.title, image: s.tabImage + (app.nav.tab == s ? "-on" : ""), value: s) { TabStackView(section: s) }
                    }
                    Tab(Section.search.title, image: Section.search.tabImage, value: Section.search, role: Self.searchRole) {
                        NavigationStack {
                            SearchView()
                                .toolbar(.hidden, for: .navigationBar)
                                .containerBackground(.clear, for: .navigation)
                        }
                        .background { AppBackground(section: .search) }
                        .modifier(TabAccent(accent: lighting.tabs[.search]!))
                        .environment(\.tabSection, .search)
                    }
                }
                .tabViewBottomAccessory(isEnabled: player.current != nil) { MiniPlayer() }
                .modifier(ChromeTint())
                // Now playing covers the tabs but leaves them in the window: stop their dot grids.
                .environment(\.dotGridPaused, app.nav.nowPlayingOpen)
                #if DEBUG
                .onAppear { MainThreadMeter.mark("library") }
                #endif
                if app.nav.nowPlayingOpen && player.current != nil {
                    // Move by the full screen height: .move(edge:) only moves by the frame inside the safe
                    // area, which left the part under the status bar showing at the bottom.
                    NowPlayingView().transition(.offset(y: screenH + 100))
                        .zIndex(10)
                }
            }
        }
        // Above the tab bar and mini player: the notices' bottom edge sits 180pt up the screen.
        .overlay(alignment: .bottom) {
            QueueNoticeView().padding(.bottom, 146).animation(Theme.ease, value: app.nav.queueNotice)
        }
        .overlay(alignment: .bottom) { MixNoticeView().padding(.bottom, 146).animation(Theme.ease, value: app.nav.mixNotice) }
        .overlay(alignment: .bottom) { ToastView().padding(.bottom, 146).animation(Theme.ease, value: app.nav.toast) }
        .overlay(alignment: .bottom) { RemoteBannerView().padding(.bottom, 146) }
        .overlay { OfflineInfo() }
        .modifier(StatusBarScheme(scheme: app.nav.heroStatusBar && !app.nav.nowPlayingOpen && !app.nav.searchOpen ? .dark : nil))
        .animation(Theme.ease, value: app.reachability.offline)
        .animation(Theme.ease, value: app.reachability.backOnline)
        .foregroundStyle(Theme.fg)
        .preferredColorScheme(app.settings.theme == .system ? nil : app.settings.theme == .light ? .light : .dark)
        .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.55), value: app.nav.nowPlayingOpen)
        .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.5), value: player.current == nil)
        .animation(.easeInOut(duration: 0.4), value: app.api == nil)
        // Settings opens as full-page screens.
        .fullScreenCover(isPresented: $nav.accountOpen) {
            // A sheet keeps the scheme it was presented with; Appearance changes it while open.
            SettingsSheet().preferredColorScheme(app.settings.theme == .system ? nil : app.settings.theme == .light ? .light : .dark)
        }
        .sheet(item: $nav.newPlaylist) { r in NewPlaylistSheet(seed: r.seed) }
        .sheet(item: $nav.addToPlaylist) { t in AddToPlaylistSheet(track: t) }
        // Over Now playing too: it is an overlay in this view, so the sheet covers it.
        .sheet(item: $nav.trackDetails) { t in TrackDetailsSheet(track: t, artwork: app.api?.url(app.catalog.artwork(t.album.id)?.medium)) }
        .sheet(item: $nav.downloadTrack) { t in
            DownloadSheet(title: t.title, tracks: [t]) { q in app.downloads.download(track: t, artwork: app.catalog.artwork(t.album.id), quality: q) }
        }
        // The hub and Now playing are lit by what's playing; album and artist pages light themselves.
        .background { LightingDriver() }
        .background { PlayingMixWatch() }
        #if DEBUG
        .onAppear { MainThreadMeter.mark("first-frame") }
        .task(id: app.api == nil) { await debugAutoplay() }
        .task(id: app.api == nil) { if app.api != nil { await PerfNavigation.runIfAsked(app: app) } }
        #endif
    }

    /// Search is its own glass circle beside the bar. On iOS 27 that is the prominent tab role;
    /// before it, the search role (which iOS 26 keeps inside the bar).
    private static var searchRole: TabRole {
        if #available(iOS 27, *) { .prominent } else { .search }
    }

    #if DEBUG
    /// `-autoplay-album <id>` starts an album on launch, for testing playback without the UI.
    private func debugAutoplay() async {
        let args = CommandLine.arguments
        guard let i = args.firstIndex(of: "-autoplay-album"), i + 1 < args.count, let api = app.api,
              let d = try? await api.run({ try await $0.album(path: .init(albumId: args[i + 1])).ok.body.json }) else { return }
        player.play(tracks: Track.albumOrder(d.tracks), from: d.name)
    }
    #endif
}

/// One library section's navigation stack. Its root is the swipeable hub, opened at this section.
/// Its only input is the section, so a pass of RootView skips it; it redraws when its own stack or accent changes.
struct TabStackView: View {
    @Environment(AppModel.self) private var app
    @Environment(Lighting.self) private var lighting
    let section: Section

    var body: some View {
        @Bindable var stack = app.nav.stacks[section]!
        NavigationStack(path: $stack.routes) {
            HubView(section: section)
                .toolbar(.hidden, for: .navigationBar)
                // Let the dot grid and cover glow show through the navigation and tab containers.
                .containerBackground(.clear, for: .navigation)
                .navigationDestination(for: Route.self) { r in
                    Group {
                        switch r {
                        case .album(let id): AlbumView(id: id)
                        case .artist(let id, let name): ArtistView(id: id, name: name)
                        case .discography(let id, let name, let filter): DiscographyView(id: id, name: name, filter: filter)
                        case .playlist: FavouritesView()
                        case .tracks: TracksView()
                        case .recentlyPlayed: RecentlyPlayedView()
                        case .recentlyAdded: RecentlyAddedView()
                        case .userPlaylist(let id): UserPlaylistView(id: id)
                        case .mix(let id): MixPage(id: id)
                        case .albums: AlbumsLibraryPage()
                        case .artists: ArtistsLibraryPage()
                        case .mixes: MixesPage()
                        case .labels: LabelsPage()
                        case .genres: GenresPage()
                        case .years: YearsPage()
                        case .group(let key, let name):
                            if case .label = key { LabelPage(key: key, name: name) } else { AlbumGroupPage(key: key, name: name) }
                        case .downloaded: DownloadedPage()
                        }
                    }
                    .containerBackground(.clear, for: .navigation)
                }
        }
        // A page on the stack covers the background with its own Wash.
        .background { AppBackground(section: section) }
        .modifier(TabAccent(accent: lighting.tabs[section]!))
        .environment(\.tabSection, section)
    }
}

/// A tab's own accent, and its tint: a hidden tab keeps the colours it had, so it doesn't redraw when another tab's
/// page changes them.
struct TabAccent: ViewModifier {
    let accent: Accent
    func body(content: Content) -> some View {
        content.environment(accent).tint(accent.coral)
    }
}

/// The tab bar's tint, in a modifier of its own so a colour change redraws only it.
struct ChromeTint: ViewModifier {
    @Environment(Accent.self) private var accent
    func body(content: Content) -> some View { content.tint(accent.coral) }
}

/// Tells `Lighting` what the screen shows. Its own view, so a push or pop re-evaluates only it.
private struct LightingDriver: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Lighting.self) private var lighting

    private struct Source: Equatable {
        let tab: Section
        let atRoot: Bool
        let nowPlayingOpen: Bool
        let playing: URL?
    }

    var body: some View {
        let source = Source(tab: app.nav.tab, atRoot: app.nav.showsPlayingCover, nowPlayingOpen: app.nav.nowPlayingOpen,
                            playing: app.api?.url(player.showing?.artwork?.medium))
        Color.clear
            .onChange(of: source, initial: true) { _, s in
                lighting.update(tab: s.tab, atRoot: s.atRoot, nowPlayingOpen: s.nowPlayingOpen, playing: s.playing)
            }
            .accessibilityHidden(true)
    }
}

/// Follows the playing mix while Coral looks for its tunes, with Coral in front and the server in reach. The mix's own page
/// follows it itself. Coming back to Coral loads the list (`loadLibrary`). Its own view, so a new track re-evaluates only it.
private struct PlayingMixWatch: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        let id = player.current?.track.id ?? ""
        let onItsPage = app.nav.path.last == .mix(id) && !app.nav.nowPlayingOpen && !app.nav.accountOpen
        let on = app.tracklists.working(id) && !onItsPage && scenePhase == .active && !app.reachability.offline
        Color.clear.accessibilityHidden(true).task(id: on ? id : nil) { if on { await app.tracklists.followPlaying(id) } }
    }
}

/// Keep the edge swipe back working while the navigation bar is hidden.
extension UINavigationController: @retroactive UIGestureRecognizerDelegate {
    override open func viewDidLoad() {
        super.viewDidLoad()
        interactivePopGestureRecognizer?.delegate = self
    }

    public func gestureRecognizerShouldBegin(_ g: UIGestureRecognizer) -> Bool {
        viewControllers.count > 1
    }
}

/// The ground, the breathing dot grid and the cover glow behind a tab's pages. Only the visible tab's hub animates.
struct AppBackground: View {
    @Environment(AppModel.self) private var app
    private let section: Section?
    private let active: Bool
    init(active: Bool) { section = nil; self.active = active }
    /// Behind a tab: it animates while the tab is selected and at its root (a page covers it with its own Wash).
    init(section: Section) { self.section = section; active = false }
    var body: some View {
        ZStack {
            Theme.ground
            DotGrid(paused: !(section.map { app.nav.tab == $0 && app.nav.stacks[$0]!.routes.isEmpty } ?? active) || app.nav.nowPlayingOpen)
            CoverGlow()
        }
        .ignoresSafeArea()
    }
}
