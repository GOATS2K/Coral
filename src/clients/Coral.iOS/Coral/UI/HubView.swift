import SwiftUI

/// Hub: the library sections side by side, swipeable, under the Liquid Glass tab bar.
/// Every section tab hosts its own copy, opened at that section; when a swipe settles on another section the tab
/// bar switches to it, so the bar and the swipe always agree.
struct HubView: View {
    @Environment(AppModel.self) private var app
    let section: Section
    @State private var page: Int?
    @State private var pull: CGFloat = 0
    /// The A–Z index's latest pick on the Artists page (a fresh value each time, so the same letter jumps again).
    @State private var artistJump: LetterJump?
    /// Sections whose large title has scrolled under the top bar (frosted inline bar).
    @State private var scrolledUnder: Set<Section> = []
    @Environment(\.colorScheme) private var scheme
    private let pullThreshold: CGFloat = 84

    init(section: Section) {
        self.section = section
        _page = State(initialValue: section.rawValue)
    }

    var body: some View {
        ZStack(alignment: .top) {
            pullIndicator
            pages
        }
        .overlay(alignment: .bottom) { bottomScrim }
        .background { FirstScanWatch(section: section) }
    }

    /// Account avatar on the right of a 44pt bar, then the section's large title (34/41 bold).
    private func header(_ s: Section) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 4) {
                OfflinePill().padding(.leading, -4)
                if !app.reachability.offline { DownloadPill() }   // on the 16pt page margin
                Spacer()
                switch s {
                case .artists: ArtistsSortButton()
                case .albums: AlbumsControls()
                case .playlists: PlaylistsControls()
                default: EmptyView()
                }
                AccountAvatar().padding(.trailing, -8)
            }
            .frame(height: 44)
            Text(s.title).font(.largeTitle.weight(.bold)).tracking(-0.7).frame(height: 41)
                .accessibilityAddTraits(.isHeader)
        }
        .padding(.bottom, 16)
    }

    /// A glass circle with "Pull to search" grows in the gap; past the threshold it turns into
    /// the accent circle with "Release to search".
    private var pullIndicator: some View {
        let ready = pull >= pullThreshold
        let light = scheme == .light
        return VStack(spacing: 6) {
            ZStack {
                if ready {
                    PullReadyCircle()
                } else {
                    // `.lg` glass: tint, a 1pt ring, a lit top edge and a soft drop shadow.
                    let ink = Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255)
                    Circle().fill(.ultraThinMaterial)
                        .overlay(Circle().fill(light ? Color.white.opacity(0.55) : Color(red: 28 / 255, green: 33 / 255, blue: 40 / 255).opacity(0.42)))
                        .overlay(Circle().strokeBorder(light ? ink.opacity(0.08) : Color.white.opacity(0.12), lineWidth: 1))
                        .overlay(Circle().strokeBorder(LinearGradient(colors: [Color.white.opacity(light ? 0.9 : 0.28), .clear], startPoint: .top, endPoint: .init(x: 0.5, y: 0.3)), lineWidth: 1))
                        .frame(width: 40, height: 40)
                        .shadow(color: light ? ink.opacity(0.14) : .black.opacity(0.35), radius: 12, y: 8)
                }
                Image(Section.search.tabImage).resizable().frame(width: ready ? 22 : 20, height: ready ? 22 : 20)
                    .foregroundStyle(ready ? (light ? Color.white : Theme.onCoral) : Theme.fg)
            }
            .frame(width: ready ? 44 : 40, height: ready ? 44 : 40)
            .scaleEffect(ready ? 1 : min(1, 0.5 + pull / pullThreshold * 0.5))
            Text(ready ? "Release to search" : "Pull to search").font(.footnote)
        }
        .frame(height: max(0, pull))
        .opacity(pull > 8 ? 1 : 0)
        .clipped()
        .animation(.easeOut(duration: 0.2), value: ready)
        .accessibilityHidden(true)
    }

    private var pages: some View {
        ScrollView(.horizontal, showsIndicators: false) {
            LazyHStack(spacing: 0) {
                page(.home) { HomePage() }
                page(.artists) { ArtistsPage(jump: artistJump) }
                    .overlay(alignment: .trailing) { LetterIndex(letters: app.catalog.artistIndex.all.letters) { artistJump = $0 } }
                page(.albums) { AlbumsPage() }
                page(.playlists) { PlaylistsPage() }
            }
            .scrollTargetLayout()
        }
        .scrollTargetBehavior(.paging)
        .scrollPosition(id: $page)
        .onScrollPhaseChange { _, phase in
            // A swipe settled on another section: select it in the tab bar, then put this copy back on its own
            // section for when its tab is picked again.
            guard phase == .idle, let p = page, p != section.rawValue, let s = Section(rawValue: p) else { return }
            app.nav.tab = s
            Task { @MainActor in page = section.rawValue }
        }
    }

    private func page<C: View>(_ s: Section, @ViewBuilder _ content: () -> C) -> some View {
        PullScroll(pull: $pull, threshold: pullThreshold, onRelease: { app.nav.searchOpen = true },
                   onScrolledUnder: { under in
                       if under != scrolledUnder.contains(s) {
                           withAnimation(.easeOut(duration: 0.18)) { if under { scrolledUnder.insert(s) } else { scrolledUnder.remove(s) } }
                       }
                   }) {
            VStack(alignment: .leading, spacing: 0) {
                header(s)
                content()
            }
        }
        .overlay(alignment: .top) { if scrolledUnder.contains(s) { inlineBar(s) } }
        .containerRelativeFrame(.horizontal)
        .id(s.rawValue)
    }

    /// Once the large title is under it: a frosted 44pt bar with the title inline and a hairline.
    private func inlineBar(_ s: Section) -> some View {
        let light = scheme == .light
        return ZStack {
            Text(s.title).font(.headline).accessibilityAddTraits(.isHeader)
            HStack { Spacer(); AccountAvatar() }
        }
        .padding(.leading, 16).padding(.trailing, 8)
        .frame(height: 44)
        .frame(maxWidth: .infinity)
        .background {
            Rectangle().fill(.ultraThinMaterial)
                .overlay((light ? Color(UIColor(hex: 0xE3E9EF)) : Color(UIColor(hex: 0x0F1318))).opacity(0.55))
                .overlay(alignment: .bottom) { (light ? Color(UIColor(hex: 0x111821)) : Color.white).opacity(0.14).frame(height: 0.5) }
                .ignoresSafeArea(edges: .top)
        }
        .transition(.opacity)
    }

    /// The content fades into the ground behind the mini player and tab bar.
    private var bottomScrim: some View {
        let g = scheme == .light ? Color(UIColor(hex: 0xE3E9EF)) : Color(UIColor(hex: 0x0F1318))
        return LinearGradient(stops: [.init(color: g.opacity(0), location: 0), .init(color: g.opacity(0.7), location: 0.55),
                                      .init(color: g.opacity(0.9), location: 1)], startPoint: .top, endPoint: .bottom)
            .frame(height: 190)
            .ignoresSafeArea(edges: .bottom)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}

// The hub's accent reads, each in a view of its own: a colour change redraws them and leaves the hub and its pages.

/// The account button: the user's initial on an accent circle.
private struct AccountAvatar: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        Button { app.nav.accountOpen = true } label: {
            Text(String(app.username.prefix(1)).uppercased())
                .font(.subheadline.weight(.semibold)).foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
                .frame(width: 32, height: 32).background(Circle().fill(accent.coral))
                .frame(width: 44, height: 44)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel("Account")
    }
}

/// Pull to search past the threshold: the accent circle.
private struct PullReadyCircle: View {
    @Environment(Accent.self) private var accent
    var body: some View {
        Circle().fill(accent.coral).frame(width: 44, height: 44)
            .shadow(color: accent.coralGlow, radius: 9, y: 6)
    }
}

/// The accent "See all".
private struct SeeAllButton: View {
    @Environment(Accent.self) private var accent
    let action: () -> Void
    var body: some View {
        Button("See all", action: action).font(.body).foregroundStyle(accent.litText)
    }
}

/// A vertical page that reports how far it is being pulled past its top, and calls `onRelease`
/// when let go beyond the threshold.
struct PullScroll<Content: View>: View {
    @Binding var pull: CGFloat
    let threshold: CGFloat
    let onRelease: () -> Void
    var onScrolledUnder: (Bool) -> Void = { _ in }
    @ViewBuilder let content: Content
    @State private var mine: CGFloat = 0

    var body: some View {
        ScrollView(.vertical, showsIndicators: false) {
            content
                .padding(.horizontal, 16)
                .padding(.bottom, 24)
        }
        .onScrollGeometryChange(for: CGFloat.self) { g in max(0, -(g.contentOffset.y + g.contentInsets.top)) } action: { _, v in
            mine = v
            pull = v
        }
        .onScrollGeometryChange(for: Bool.self) { g in g.contentOffset.y + g.contentInsets.top > 70 } action: { _, under in
            onScrolledUnder(under)
        }
        .onScrollPhaseChange { old, new in
            if old == .interacting, new != .interacting, mine >= threshold { onRelease() }
        }
    }
}

// MARK: Sections

struct HomePage: View {
    @Environment(AppModel.self) private var app
    @State private var discover: [AlbumRecommendation] = []
    @State private var discoverFrom: Album?
    @State private var sample: [Album] = []
    @Environment(\.colorScheme) private var scheme
    @Environment(\.tabSection) private var tab
    @Environment(\.scenePhase) private var scenePhase

    var body: some View {
        // Offline, every section keeps only what's downloaded, and empty sections drop out. The lists are made once
        // per change (AlbumOrder, Listening): body only reads them.
        let offline = app.reachability.offline
        let albums = offline ? app.catalog.albumOrder.albums(.added, downloaded: app.downloads.localAlbums) : app.catalog.albums
        LazyVStack(alignment: .leading, spacing: 28) {
            if app.catalog.albums.isEmpty {
                if offline { OfflineEmpty() } else { LibraryStatus(section: .home) }
            } else if albums.isEmpty {
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Downloads") {
                    app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true
                }
            } else {
                if !offline, let n = app.analysisNotice.notice {
                    AnalysisNoticeCard(fraction: n.fraction, progress: n.progress) {
                        withAnimation(.easeOut(duration: 0.2)) { app.analysisNotice.hide(server: app.server) }
                    }
                    .transition(.opacity)
                }
                VStack(alignment: .leading, spacing: 0) {
                    // The accent "See all", on the title's baseline.
                    HStack(alignment: .firstTextBaseline) {
                        Text("Recently added").font(.title2.weight(.bold)).tracking(-0.2).accessibilityAddTraits(.isHeader)
                        Spacer()
                        SeeAllButton { app.nav.path.append(Route.recentlyAdded) }
                            .accessibilityLabel("See all recently added")
                            .accessibilityIdentifier("home-recently-added")
                    }
                    .padding(.bottom, 12)
                    AlbumRail(albums: Array(albums.prefix(24)), margin: 16)
                }
                if !sample.isEmpty {
                    VStack(alignment: .leading, spacing: 0) {
                        SectionTitle(title: "Not played yet", hig: true)
                        AlbumRail(albums: sample, small: true, margin: 16)
                    }
                }
                FavouriteArtists(offline: offline)
                let discover = offline ? discover.filter { app.hasFiles(album: $0.album.id) } : discover
                if !(offline && discover.isEmpty) {
                VStack(alignment: .leading, spacing: 0) {
                    SectionTitle(title: "New to you", hig: true)
                    if discover.isEmpty {
                        Text(discoverFrom == nil
                             ? "Play a few albums. New music that sounds like them shows up here."
                             : "Nothing new that sounds like \(discoverFrom!.name) yet.")
                            .font(.subheadline).foregroundStyle(Theme.dim).lineSpacing(2)
                    } else {
                        AlbumRail(albums: discover.map(\.album), small: true, margin: 16)
                    }
                }
                }
            }
        }
        .task(id: "\(app.catalog.albums.count) \(app.reachability.offline) \(app.listening.merges)") { pickSample() }
        .task(id: app.listening.lastAlbum) { await loadDiscover() }
        // The analysis card's status reads: only while this Home is the one on screen, with the app in front.
        // A library load (the count) and coming back to the app start them again.
        .task(id: "\(tab == .home && app.nav.tab == .home && scenePhase == .active) \(app.catalog.albums.count) \(String(describing: app.role))") {
            guard tab == .home, app.nav.tab == .home, scenePhase == .active else { return }
            await app.analysisNotice.watch()
        }
    }

    /// A fresh handful of albums you haven't played, beyond the ones already in Recently added.
    /// Offline, picked from the downloaded albums.
    private func pickSample() {
        let pool = app.reachability.offline ? app.catalog.albumOrder.albums(.added, downloaded: app.downloads.localAlbums) : app.catalog.albums
        let recent = Set(pool.prefix(24).map(\.id))
        let played = app.listening.history.albums
        sample = Array(pool.filter { !recent.contains($0.id) && played[$0.id] == nil && $0.artworks != nil }.shuffled().prefix(20))
    }

    private func loadDiscover() async {
        guard let id = app.listening.lastAlbum, let api = app.api else { return }
        discoverFrom = app.catalog.albumsById[id]
        let recs = (try? await api.run { try await $0.recommendationsForAlbum(path: .init(albumId: id)).ok.body.json }) ?? []
        let played = app.listening.history.albums
        discover = recs.filter { played[$0.album.id] == nil && $0.album.id != id }
    }
}

/// Home's Favourites: the artists played most on this phone (Listening ranks them once per play). Its own view, so
/// only it redraws when the ranking changes. Offline, only artists with something downloaded, and it hides when none.
private struct FavouriteArtists: View {
    @Environment(AppModel.self) private var app
    let offline: Bool

    var body: some View {
        let ranked = app.listening.rankedArtists
        let downloaded = offline ? app.downloadedArtistIds : []
        let favs = (offline ? ranked.lazy.filter { downloaded.contains($0) }.prefix(20).map { $0 } : Array(ranked.prefix(20)))
            .compactMap { app.catalog.artistIndex.byId[$0] }
        if !(offline && favs.isEmpty) {
        VStack(alignment: .leading, spacing: 0) {
            SectionTitle(title: "Favourites", hig: true)
            if favs.isEmpty {
                Text("Play a few albums. Artists you play often appear here.")
                    .font(.subheadline).foregroundStyle(Theme.dim).lineSpacing(2)
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(alignment: .top, spacing: 18) {
                        ForEach(favs) { a in
                            Button { app.nav.path.append(Route.artist(a.id, a.name)) } label: {
                                VStack(spacing: 6) {
                                    Cover(url: app.api?.url(a.albums.first { $0.artworks != nil }?.artworks?.small), circle: true)
                                        .frame(width: 72, height: 72).shadow(color: .black.opacity(0.25), radius: 10, y: 8)
                                    Text(a.name).font(.footnote.weight(.semibold)).lineLimit(1).frame(maxWidth: 80)
                                }
                                .greyed(app.greyed(artist: a.id))
                                .frame(width: 80)
                            }
                            .buttonStyle(PressStyle())
                        }
                    }
                    .padding(.horizontal, 16)
                }
                .padding(.horizontal, -16)
            }
        }
        }
    }
}

/// A library tab with no albums: a ring and the scan's line or "Loading your library…", the server's message and Try
/// again, or the empty page once the library is known to be empty.
struct LibraryStatus: View {
    @Environment(AppModel.self) private var app
    let section: Section

    var body: some View {
        let scan = app.firstScan.state.text()
        let error = app.catalog.libraryError ?? app.firstScan.error
        if app.firstScan.confirmedEmpty, scan == nil, error == nil, !app.reachability.offline {
            EmptyLibrary(section: section)
        } else {
            status(scan: scan, error: error)
        }
    }

    private func status(scan: String?, error: String?) -> some View {
        VStack(alignment: .leading, spacing: 14) {
            if app.reachability.offline {
                // An offline tab before the library has ever loaded.
                OfflineEmpty()
            } else if scan == nil, let error {
                Text(error).font(.subheadline).lineSpacing(2).foregroundStyle(Theme.dim)
                    .accessibilityIdentifier("library-error")
                PillButton(title: "Try again") { Task { await app.firstScan.round() } }.padding(.vertical, -6)
            } else {
                Spinner()
                Text(scan ?? "Loading your library…").font(.subheadline).monospacedDigit().foregroundStyle(Theme.dim)
            }
        }
        .padding(.top, 8)
        .padding(.trailing, 16)
        .accessibilityElement(children: .contain)
    }
}

/// 22pt ring, 2.5pt, a quarter in the dim colour over the rest at .25.
struct Spinner: View {
    /// Pages draw the ring in the separator token and the head in the cover-tinted secondary.
    var ring: Color = Theme.dim.opacity(0.25)
    var head: Color = Theme.dim
    /// The mini player's: 15.6pt with a 2.2pt line.
    var diameter: CGFloat = 19.5
    var line: CGFloat = 2.5
    @State private var spin = false
    var body: some View {
        ZStack {
            Circle().stroke(ring, lineWidth: line)
            Circle().trim(from: 0, to: 0.25).stroke(head, style: StrokeStyle(lineWidth: line))
                .rotationEffect(.degrees(spin ? 360 : 0))
        }
        .frame(width: diameter, height: diameter)
        .frame(width: 22, height: 22)
        .onAppear { withAnimation(.linear(duration: 1).repeatForever(autoreverses: false)) { spin = true } }
        .accessibilityLabel("Loading")
    }
}


/// Four covers in a 2×2 grid, the playlist stand-in for album art.
struct Mosaic: View {
    @Environment(AppModel.self) private var app
    enum Size { case small, medium }
    let artworks: [Artwork?]
    var size: Size = .medium

    var body: some View {
        var seen = Set<String>()
        let urls = artworks.compactMap { $0 }.filter { seen.insert($0.medium).inserted }
            .map { app.api?.url(size == .small ? $0.small : $0.medium) }
        return Group {
            if urls.count >= 4 {
                Grid(horizontalSpacing: 0, verticalSpacing: 0) {
                    GridRow { Cover(url: urls[0], radius: 0); Cover(url: urls[1], radius: 0) }
                    GridRow { Cover(url: urls[2], radius: 0); Cover(url: urls[3], radius: 0) }
                }
            } else {
                Cover(url: urls.first ?? nil, radius: 0)
            }
        }
        .aspectRatio(1, contentMode: .fit)
    }
}
