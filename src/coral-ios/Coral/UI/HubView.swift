import SwiftUI

/// Hub: the library sections side by side, swipeable, under the Liquid Glass tab bar (canvas round 12).
/// Every section tab hosts its own copy, opened at that section; when a swipe settles on another section the tab
/// bar switches to it, so the bar and the swipe always agree.
struct HubView: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let section: Section
    @State private var page: Int?
    @State private var pull: CGFloat = 0
    /// The A–Z index's latest pick on the Artists page (a fresh value each time, so the same letter jumps again).
    @State private var artistJump: LetterJump?
    /// Sections whose large title has scrolled under the top bar (R15HomeSections: frosted inline bar).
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
        .task { if app.albums.isEmpty { await app.loadLibrary() } }
    }

    private var avatar: some View {
        Button { app.accountOpen = true } label: {
            Text(String(app.username.prefix(1)).uppercased())
                .font(.subheadline.weight(.semibold)).foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
                .frame(width: 32, height: 32).background(Circle().fill(accent.coral))
                .frame(width: 44, height: 44)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel("Account")
    }

    /// Account avatar on the right of a 44pt bar, then the section's large title (34/41 bold).
    private func header(_ s: Section) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack(spacing: 4) {
                OfflinePill().padding(.leading, -4)
                Spacer()
                switch s {
                case .artists: ArtistsSortButton()
                case .albums: AlbumsControls()
                case .playlists: PlaylistsControls()
                default: EmptyView()
                }
                avatar.padding(.trailing, -8)
            }
            .frame(height: 44)
            Text(s.title).font(.largeTitle.weight(.bold)).tracking(-0.7).frame(height: 41)
                .accessibilityAddTraits(.isHeader)
        }
        .padding(.bottom, 16)
    }

    /// R16PullSearch: a glass circle with "Pull to search" grows in the gap; past the threshold it turns into
    /// the accent circle with "Release to search".
    private var pullIndicator: some View {
        let ready = pull >= pullThreshold
        let light = scheme == .light
        return VStack(spacing: 6) {
            ZStack {
                if ready {
                    Circle().fill(accent.coral).frame(width: 44, height: 44)
                        .shadow(color: accent.coralGlow, radius: 9, y: 6)
                } else {
                    // R12/R16 `.lg` glass: tint, a 1pt ring, a lit top edge and a soft drop shadow.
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
                    .overlay(alignment: .trailing) { LetterIndex(letters: ArtistsPage.letters(app.artists)) { artistJump = $0 } }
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
            app.tab = s
            Task { @MainActor in page = section.rawValue }
        }
    }

    private func page<C: View>(_ s: Section, @ViewBuilder _ content: () -> C) -> some View {
        PullScroll(pull: $pull, threshold: pullThreshold, onRelease: { app.searchOpen = true },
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

    /// Once the large title is under it: a frosted 44pt bar with the title inline and a hairline (R15HomeSections).
    private func inlineBar(_ s: Section) -> some View {
        let light = scheme == .light
        return ZStack {
            Text(s.title).font(.headline).accessibilityAddTraits(.isHeader)
            HStack { Spacer(); avatar }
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

    /// R12HubTabBar: the content fades into the ground behind the mini player and tab bar.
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
    @Environment(Accent.self) private var accent
    @Environment(AppModel.self) private var app
    @State private var discover: [AlbumRecommendation] = []
    @State private var discoverFrom: Album?
    @State private var sample: [Album] = []
    @State private var trying = false
    @Environment(\.colorScheme) private var scheme

    var body: some View {
        LazyVStack(alignment: .leading, spacing: 28) {
            if app.offline {
                offlineHome
            } else if app.albums.isEmpty {
                LibraryStatus()
            } else {
                VStack(alignment: .leading, spacing: 0) {
                    // R12HubTabBar: the accent "See all", on the title's baseline.
                    HStack(alignment: .firstTextBaseline) {
                        Text("Recently added").font(.title2.weight(.bold)).tracking(-0.2).accessibilityAddTraits(.isHeader)
                        Spacer()
                        Button("See all") { app.path.append(Route.recentlyAdded) }
                            .font(.body).foregroundStyle(accent.litText)
                            .accessibilityLabel("See all recently added")
                            .accessibilityIdentifier("home-recently-added")
                    }
                    .padding(.bottom, 12)
                    AlbumRail(albums: Array(app.albums.prefix(24)), margin: 16)
                }
                if !sample.isEmpty {
                    VStack(alignment: .leading, spacing: 0) {
                        SectionTitle(title: "Not played yet", hig: true)
                        AlbumRail(albums: sample, small: true, margin: 16)
                    }
                }
                favourites(app.artists)
                VStack(alignment: .leading, spacing: 0) {
                    SectionTitle(title: "New to you", hig: true)
                    if discover.isEmpty {
                        Text(discoverFrom == nil
                             ? "Play a few albums and music you haven’t heard yet that sounds like them will show up here."
                             : "Nothing new that sounds like \(discoverFrom!.name) yet.")
                            .font(.subheadline).foregroundStyle(Theme.dim).lineSpacing(2)
                    } else {
                        AlbumRail(albums: discover.map(\.album), small: true, margin: 16)
                    }
                }
            }
        }
        .task(id: app.albums.count) { pickSample() }
        .task(id: app.history.lastAlbum) { await loadDiscover() }
    }

    /// R63HomeOffline: each section keeps only downloaded albums and hides when it has none; no See all.
    /// R63HomeOfflineEmpty: nothing downloaded at all.
    @ViewBuilder private var offlineHome: some View {
        let local = downloadedAlbums
        // Every downloaded album, newest first (not just the 24 online Home shows).
        let recent = app.albums.filter { local.contains($0.id) }
        let unplayed = sample.filter { local.contains($0.id) }
        let artists = app.artists.filter { a in a.albums.contains { local.contains($0.id) } }
        let fresh = discover.map(\.album).filter { local.contains($0.id) }
        if recent.isEmpty && unplayed.isEmpty && fresh.isEmpty {
            // R63HomeOfflineEmpty: centred, 32pt from each side, about a third of the way down.
            VStack(spacing: 0) {
                Text("Nothing downloaded yet").font(.title3.weight(.bold)).accessibilityAddTraits(.isHeader)
                Text("Coral can’t reach your server. Music you download plays here when you’re offline.")
                    .font(.subheadline).foregroundStyle(accent.secondary).multilineTextAlignment(.center)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.top, 8)
                Button { Task { trying = true; await app.checkServer(); trying = false } } label: {
                    Text(trying ? "Trying…" : "Try again").font(.headline).foregroundStyle(Theme.fg)
                        .padding(.horizontal, 22).padding(.vertical, 6).frame(minHeight: 44)
                        .background(Capsule().fill(scheme == .light ? Color(UIColor(hex: 0x111821, alpha: 0.084)) : Color.white.opacity(0.12)))
                }
                .buttonStyle(PressStyle()).padding(.top, 20)
            }
            .frame(maxWidth: .infinity)
            // The page already insets 16pt on the left; 16 more each side centres it 32pt in (R63HomeOfflineEmpty).
            .padding(.horizontal, 16)
            .padding(.top, 140)
        } else {
            if !recent.isEmpty {
                VStack(alignment: .leading, spacing: 0) {
                    SectionTitle(title: "Recently added", hig: true)
                    AlbumRail(albums: recent, margin: 16)
                }
            }
            if !unplayed.isEmpty {
                VStack(alignment: .leading, spacing: 0) {
                    SectionTitle(title: "Not played yet", hig: true)
                    AlbumRail(albums: unplayed, small: true, margin: 16)
                }
            }
            favourites(artists, hideEmpty: true)
            if !fresh.isEmpty {
                VStack(alignment: .leading, spacing: 0) {
                    SectionTitle(title: "New to you", hig: true)
                    AlbumRail(albums: fresh, small: true, margin: 16)
                }
            }
        }
    }

    /// Albums with at least one track on the phone.
    private var downloadedAlbums: Set<String> {
        let d = app.downloads
        _ = d.onDisk
        return Set(d.items.flatMap { $0.entries }.filter { d.isOnDisk($0) }.map(\.track.album.id))
    }

    @ViewBuilder private func favourites(_ pool: [LibraryArtist], hideEmpty: Bool = false) -> some View {
        let favs = pool.filter { app.history.artists[$0.id] != nil }
            .sorted { app.history.artists[$0.id]! > app.history.artists[$1.id]! }
            .prefix(20)
        if !(hideEmpty && favs.isEmpty) {
        VStack(alignment: .leading, spacing: 0) {
            SectionTitle(title: "Favourites", hig: true)
            if favs.isEmpty {
                Text("Play a few albums and the artists you come back to will show up here.")
                    .font(.subheadline).foregroundStyle(Theme.dim).lineSpacing(2)
            } else {
                ScrollView(.horizontal, showsIndicators: false) {
                    HStack(alignment: .top, spacing: 18) {
                        ForEach(Array(favs)) { a in
                            Button { app.path.append(Route.artist(a.id, a.name)) } label: {
                                VStack(spacing: 6) {
                                    Cover(url: app.api?.url(a.albums.first { $0.artworks != nil }?.artworks?.small), circle: true)
                                        .frame(width: 72, height: 72).shadow(color: .black.opacity(0.25), radius: 10, y: 8)
                                    Text(a.name).font(.footnote.weight(.semibold)).lineLimit(1).frame(maxWidth: 80)
                                }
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

    /// A fresh handful of albums you haven't played, beyond the ones already in Recently added.
    private func pickSample() {
        let recent = Set(app.albums.prefix(24).map(\.id))
        sample = Array(app.albums.filter { !recent.contains($0.id) && app.history.albums[$0.id] == nil && $0.artworks != nil }.shuffled().prefix(20))
    }

    private func loadDiscover() async {
        guard let id = app.history.lastAlbum, let api = app.api else { return }
        discoverFrom = app.albumsById[id]
        let recs = (try? await api.run { try await $0.recommendationsForAlbum(path: .init(albumId: id)).ok.body.json }) ?? []
        discover = recs.filter { app.history.albums[$0.album.id] == nil && $0.album.id != id }
    }
}

/// R16HomeLoading / R16HomeLoadError: a ring and "Loading your library…", or the server's message and Try again.
struct LibraryStatus: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            if let e = app.libraryError {
                Text(e).font(.subheadline).lineSpacing(2).foregroundStyle(Theme.dim)
                PillButton(title: "Try again") { Task { await app.loadLibrary() } }.padding(.vertical, -6)
            } else {
                Spinner()
                Text("Loading your library…").font(.subheadline).foregroundStyle(Theme.dim)
            }
        }
        .padding(.top, 8)
        .padding(.trailing, 16)
        .accessibilityElement(children: .contain)
    }
}

/// 22pt ring, 2.5pt, a quarter in the dim colour over the rest at .25.
struct Spinner: View {
    /// R17PageLoading draws the ring in the separator token and the head in the cover-tinted secondary.
    var ring: Color = Theme.dim.opacity(0.25)
    var head: Color = Theme.dim
    /// R31MiniLoading: 15.6pt with a 2.2pt line.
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
