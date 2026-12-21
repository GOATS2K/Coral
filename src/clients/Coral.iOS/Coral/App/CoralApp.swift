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
    @State private var volumeKeys: VolumeKeys
    @Environment(\.scenePhase) private var scenePhase

    init() {
        #if DEBUG
        MainThreadMeter.startIfAsked()
        #endif
        let player = Player()
        let remote = RemoteControl(player: player)
        let keys = VolumeKeys(remote: remote, system: AudioSessionVolume())
        // Playing here: the volume buttons are the iPhone's again before Player claims the session.
        player.beforeClaim = { await keys.endNow() }
        player.releaseSession = { keys.playerStopped() }
        // The silence while another device plays (task 374) shares the volume buttons' session work, so neither
        // ends the other's session; the watch uses the silence's session while it holds.
        player.silence.chain = { body in keys.chain(body) }
        player.silence.afterStop = { await keys.silenceStopped() }
        keys.sessionHeld = { player.silence.holding }
        _player = State(initialValue: player)
        _remote = State(initialValue: remote)
        _volumeKeys = State(initialValue: keys)
    }

    var body: some Scene {
        WindowGroup {
            #if DEBUG
            if let design = VolumePanelDesign.launched ?? TrackDetailsDesign.launched { design } else { root }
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
                player.app = app; remote.app = app; app.remote = remote
                #if DEBUG
                UITestProbe.install()
                let args = CommandLine.arguments
                if args.contains("-uitest-live-demo") || args.contains("-uitest-live-waiting") || args.contains("-uitest-live-stale") {
                    app.downloads.liveDemo(waiting: args.contains("-uitest-live-waiting"), stale: args.contains("-uitest-live-stale"))
                }
                #endif
            }
            // The Live Activity's Downloads (coral://downloads): Settings › Downloads.
            .onOpenURL { url in
                guard url.scheme == "coral", url.host == "downloads", app.api != nil else { return }
                app.settingsOpensDownloads = true; app.accountOpen = true
            }
            // Play on: on the playback hub while signed in.
            .task(id: app.api.map(ObjectIdentifier.init)) {
                if let api = app.api { remote.connect(api: api) } else { remote.disconnect() }
            }
            // The volume buttons: watched while the app is open and another device with a volume plays.
            .onChange(of: scenePhase, initial: true) { _, phase in volumeKeys.setActive(phase == .active) }
            .onChange(of: remote.volume != nil) { _, on in
                volumeKeys.update()
                #if DEBUG
                // Shots of the live panel (the simulator has no volume buttons): shown while a device with a volume
                // plays, over Settings with -volume-panel-over-settings.
                let args = CommandLine.arguments
                if on, args.contains("-volume-panel-live") {
                    remote.panelDuration = .seconds(3600)
                    remote.showVolumePanel()
                    if args.contains("-volume-panel-over-settings") { app.accountOpen = true }
                }
                #endif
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
        @Bindable var app = app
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
            } else {
                TabView(selection: $app.tab) {
                    ForEach(Section.library, id: \.self) { s in
                        // Outline icons, a touch heavier when selected.
                        Tab(s.title, image: s.tabImage + (app.tab == s ? "-on" : ""), value: s) { TabStackView(section: s) }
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
                .environment(\.dotGridPaused, app.nowPlayingOpen)
                if app.nowPlayingOpen && player.current != nil {
                    // Move by the full screen height: .move(edge:) only moves by the frame inside the safe
                    // area, which left the part under the status bar showing at the bottom.
                    NowPlayingView().transition(.offset(y: screenH + 100))
                        .zIndex(10)
                }
            }
        }
        // Above the tab bar and mini player: the notices' bottom edge sits 180pt up the screen.
        .overlay(alignment: .bottom) {
            QueueNoticeView().padding(.bottom, 146).animation(Theme.ease, value: app.queueNotice)
        }
        .overlay(alignment: .bottom) { ToastView().padding(.bottom, 146).animation(Theme.ease, value: app.toast) }
        .overlay(alignment: .bottom) { RemoteBannerView().padding(.bottom, 146) }
        .overlay { OfflineInfo() }
        // The volume panel, in its own window over everything (sheets and full-screen covers too).
        .background { VolumePanelWindowInstaller(app: app, remote: remote, accent: lighting.chrome) }
        .modifier(StatusBarScheme(scheme: app.heroStatusBar && !app.nowPlayingOpen && !app.searchOpen ? .dark : nil))
        .animation(Theme.ease, value: app.offline)
        .animation(Theme.ease, value: app.backOnline)
        .foregroundStyle(Theme.fg)
        .preferredColorScheme(app.theme == .system ? nil : app.theme == .light ? .light : .dark)
        .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.55), value: app.nowPlayingOpen)
        .animation(.timingCurve(0.22, 1, 0.36, 1, duration: 0.5), value: player.current == nil)
        .animation(.easeInOut(duration: 0.4), value: app.api == nil)
        // Settings opens as full-page screens.
        .fullScreenCover(isPresented: $app.accountOpen) {
            // A sheet keeps the scheme it was presented with; Appearance changes it while open.
            SettingsSheet().preferredColorScheme(app.theme == .system ? nil : app.theme == .light ? .light : .dark)
        }
        .sheet(item: $app.newPlaylist) { r in NewPlaylistSheet(seed: r.seed) }
        .sheet(item: $app.addToPlaylist) { t in AddToPlaylistSheet(track: t) }
        // Over Now playing too: it is an overlay in this view, so the sheet covers it.
        .sheet(item: $app.trackDetails) { t in TrackDetailsSheet(track: t, artwork: app.api?.url(app.artwork(t.album.id)?.medium)) }
        .sheet(item: $app.downloadTrack) { t in
            DownloadSheet(title: t.title, tracks: [t]) { q in app.downloads.download(track: t, artwork: app.artwork(t.album.id), quality: q) }
        }
        // The hub and Now playing are lit by what's playing; album and artist pages light themselves.
        .background { LightingDriver() }
        #if DEBUG
        .task(id: app.api == nil) { await debugAutoplay(); await RatingDesign.apply(app: app, player: player) }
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
        @Bindable var stack = app.stacks[section]!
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
private struct ChromeTint: ViewModifier {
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
        let source = Source(tab: app.tab, atRoot: app.stacks[app.tab]!.routes.isEmpty, nowPlayingOpen: app.nowPlayingOpen,
                            playing: app.api?.url(player.current?.artwork?.medium))
        Color.clear
            .onChange(of: source, initial: true) { _, s in
                lighting.update(tab: s.tab, atRoot: s.atRoot, nowPlayingOpen: s.nowPlayingOpen, playing: s.playing)
            }
            .accessibilityHidden(true)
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
            DotGrid(paused: !(section.map { app.tab == $0 && app.stacks[$0]!.routes.isEmpty } ?? active) || app.nowPlayingOpen)
            CoverGlow()
        }
        .ignoresSafeArea()
    }
}
