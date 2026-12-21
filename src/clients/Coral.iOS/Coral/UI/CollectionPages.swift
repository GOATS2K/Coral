import SwiftUI

// The Playlists tab's library pages and Home's Recently added: Favourites, Tracks, Recently played and Recently
// added. They share one shell: the page wash,
// "‹ Back", a 34pt title, and the content under it.

/// A large-title page: the bar shows the title once it scrolls under it.
struct CollectionPage<Content: View, Trailing: View>: View {
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    let route: Route
    let title: String
    @ViewBuilder let trailing: () -> Trailing
    @ViewBuilder let content: () -> Content
    @State private var scrolled = false

    var body: some View {
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(glow: accent.glow, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom, glowY: -200, page: true)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 0) {
                        Text(title).font(.largeTitle.weight(.bold)).tracking(-0.68).lineLimit(2)
                            .accessibilityAddTraits(.isHeader)
                        content()
                    }
                    .padding(.horizontal, 16).padding(.top, 3).padding(.bottom, 150)
                }
                .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 44 } action: { _, v in
                    withAnimation(.easeOut(duration: 0.18)) { scrolled = v }
                }
                .safeAreaInset(edge: .top, spacing: 0) {
                    PageBar(back: app.backTitle(route, in: section), title: scrolled ? title : nil, frosted: scrolled, trailing: trailing)
                }
            }
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
    }
}

extension CollectionPage where Trailing == EmptyView {
    init(route: Route, title: String, @ViewBuilder content: @escaping () -> Content) {
        self.init(route: route, title: title, trailing: { EmptyView() }, content: content)
    }
}

/// Track row: 44pt cover, 17pt title, 15pt artist, ··· with the track menu; 60pt with a hairline.
struct LibraryTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let track: Track
    /// When the load failed, the downloaded tracks shown in place of the library carry the ↓ mark.
    var marked = false
    let action: () -> Void

    var body: some View {
        let playing = player.current?.track.id == track.id
        HStack(spacing: 4) {
            Button(action: action) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url(app.artwork(track.album.id)?.small), radius: 6).frame(width: 44, height: 44)
                        .overlay { if playing { ArtPlayingBars(radius: 6) } }
                    VStack(alignment: .leading, spacing: 1) {
                        Text(track.title).font(.callout.weight(playing ? .semibold : .regular)).lineLimit(1)
                            .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text(track.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    if marked { TrackDownloadMark(trackId: track.id, item: nil, always: true) }
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityAddTraits(playing ? .isSelected : [])
            Menu { TrackMenuItems(track: track) } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -12)
            .accessibilityLabel("More options for \(track.title)")
        }
        .padding(.vertical, 6).frame(minHeight: 60)
        .overlay(alignment: .bottom) { Hairline() }
    }
}

/// The coral-on-glass segmented control.
struct PageSegments<Value: Hashable>: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Binding var selection: Value
    let options: [(Value, String)]

    var body: some View {
        let light = scheme == .light
        HStack(spacing: 0) {
            ForEach(options, id: \.0) { value, label in
                let on = selection == value
                Button { withAnimation(.easeOut(duration: 0.18)) { selection = value } } label: {
                    Text(label).font(.subheadline.weight(on ? .semibold : .regular))
                        .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                        .frame(maxWidth: .infinity).padding(.vertical, 4).frame(minHeight: 32)
                        .background(Capsule().fill(on ? AnyShapeStyle(accent.pageCoral) : AnyShapeStyle(Color.clear)))
                        .contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .accessibilityAddTraits(on ? .isSelected : [])
                .accessibilityIdentifier("segment-\(label)")
            }
        }
        .padding(3)
        .background(Capsule().fill(PagePill.fill(light)))
        .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
        .frame(minHeight: 44)
    }
}

@MainActor private func startPlaying(_ player: Player, _ tracks: [Track], at i: Int = 0, shuffled: Bool = false, from source: String) {
    guard !tracks.isEmpty else { return }
    player.shuffle = shuffled
    player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : i, from: source)
}

// MARK: Favourites

struct FavouritesView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    enum Segment: Hashable { case tracks, albums, artists }
    @State private var segment = Segment.tracks
    @State private var tracks: [Track]?
    @State private var albums: [Album]?
    @State private var artists: [ArtistListItem]?
    @State private var error: String?

    var body: some View {
        CollectionPage(route: .playlist, title: "Favourites") {
            PageSegments(selection: $segment, options: [(.tracks, "Tracks"), (.albums, "Albums"), (.artists, "Artists")])
                .padding(.top, 14)
            switch segment {
            case .tracks:
                let list = tracks ?? []
                if !list.isEmpty {
                    PlayShuffle(name: "Favourites", play: { startPlaying(player, list, from: "Favourites") },
                                shuffle: { startPlaying(player, list, shuffled: true, from: "Favourites") }, fill: true)
                        .padding(.top, 14).padding(.bottom, 4)
                }
                LazyVStack(spacing: 0) {
                    ForEach(Array(list.enumerated()), id: \.element.id) { i, t in
                        LibraryTrackRow(track: t) { startPlaying(player, list, at: i, from: "Favourites") }
                    }
                }
                status(loaded: tracks != nil, empty: list.isEmpty, hint: "No favourite tracks yet. Tap ♡ on Now playing or in any track’s ··· menu.")
            case .albums:
                let list = albums ?? []
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                    ForEach(list) { a in AlbumCard(album: a, tinted: true) }
                }
                .padding(.top, 18)
                status(loaded: albums != nil, empty: list.isEmpty, hint: "No favourite albums yet. Tap ♡ on any album.")
            case .artists:
                let list = artists ?? []
                LazyVStack(spacing: 0) {
                    ForEach(list, id: \.id) { a in FavouriteArtistRow(id: a.id, name: a.name, count: plural(Int(a.releaseCount), "release"), artwork: a.artwork) }
                }
                .padding(.top, 8)
                status(loaded: artists != nil, empty: list.isEmpty, hint: "No favourite artists yet. Tap ♡ on any artist.")
            }
        }
        .onAppear { lighting?.lightPage(app.api?.url(tracks?.first.flatMap { app.artwork($0.album.id) }?.medium), in: section) }
        .task { await load() }
        // A heart changed elsewhere: follow it.
        .onChange(of: app.favourites.version) { Task { await load() } }
    }

    @ViewBuilder private func status(loaded: Bool, empty: Bool, hint: String) -> some View {
        if let error, !loaded {
            PageError(message: error) { self.error = nil; Task { await load() } }.padding(.top, 20)
        } else if !loaded {
            Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
        } else if empty {
            Text(hint).font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20)
        }
    }

    private func load() async {
        guard let api = app.api else { return }
        // Task 105: the three lists get the first-load limit together (4 s), then the page error. One limit for the
        // page, so one slow moment doesn't count three times toward offline.
        do {
            let all = try await withTimeout(CoralAPI.firstLoadTimeout) {
                // Not reported one by one: the page counts its failure once, below.
                async let t = api.run(report: false) { try await $0.favoriteTracks().ok.body.json }
                async let al = api.run(report: false) { try await $0.favoriteAlbums().ok.body.json }
                async let ar = api.run(report: false) { try await $0.favoriteArtists().ok.body.json }
                return try await FavouriteLists(tracks: t.orderedTracks, albums: al, artists: ar)
            }
            tracks = all.tracks
            albums = all.albums
            artists = all.artists.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        } catch {
            guard !Task.isCancelled else { return }
            // A network failure or the shared limit running out counts once toward offline, however many calls failed.
            if (error as? APIError)?.isNetwork == true { app.requestFailed() }
            self.error = error.localizedDescription
        }
        lighting?.lightPage(app.api?.url(tracks?.first.flatMap { app.artwork($0.album.id) }?.medium), in: section)
    }
}

/// Favourites' artist row: 48pt round picture, name, release count, chevron.
private struct FavouriteArtistRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let id: String
    let name: String
    /// The server's release count, which comes with the favourite.
    let count: String
    /// The favourite's own artwork, so the picture doesn't wait for the artist list.
    let artwork: Artwork?
    var body: some View {
        Button { app.path.append(Route.artist(id, name)) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url((artwork ?? app.artistCover(id))?.small), circle: true).frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 0) {
                    Text(name).font(.body).lineLimit(1)
                    Text(count).font(.subheadline).foregroundStyle(accent.secondary)
                }
                Spacer(minLength: 8)
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(name), \(count)")
    }
}

// MARK: Tracks

struct TracksView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @AppStorage("tracksSort") private var sort = "title"
    @State private var query = ""
    @State private var sorting = false

    var body: some View {
        // Task 105: the downloaded tracks at once, until (or unless) the server's list arrives.
        let all = app.library.shown
        let local = app.library.tracks == nil && all != nil
        let shown = filtered(all ?? [])
        let groups = Self.groups(shown, by: sort)
        CollectionPage(route: .tracks, title: "Tracks", trailing: {
            Button { sorting = true } label: {
                Image(systemName: "arrow.up.arrow.down").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle()).accessibilityLabel("Sort tracks")
            .sortMenu("Sort by", isPresented: $sorting, selection: $sort, options: [("title", "Title"), ("artist", "Artist")])
        }) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 16)).foregroundStyle(accent.secondary)
                TextField("", text: $query, prompt: Text("Find in tracks").foregroundStyle(Theme.fg.opacity(0.7)))
                    .font(.body).autocorrectionDisabled().textInputAutocapitalization(.never)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(accent.secondary) }
                        .accessibilityLabel("Clear")
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 4).frame(minHeight: 36)
            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(PagePill.fill(scheme == .light)))
            .padding(.top, 14)
            if let all {
                // The server didn't answer: the downloaded tracks stay under the notice.
                if local, app.library.tracksError != nil, !app.offline {
                    LoadFailedNotice { Task { await app.library.loadTracks(force: true) } }.padding(.top, 20)
                }
                Text(plural(shown.count, "track")).font(.subheadline).foregroundStyle(accent.secondary)
                    .monospacedDigit().padding(.top, local && app.library.tracksError != nil && !app.offline ? 16 : 12)
                if !shown.isEmpty {
                    PlayShuffle(name: "all tracks", play: { startPlaying(player, shown, from: "Tracks") },
                                shuffle: { startPlaying(player, shown, shuffled: true, from: "Tracks") }, fill: true)
                        .padding(.top, 12)
                }
                LazyVStack(alignment: .leading, spacing: 0, pinnedViews: []) {
                    ForEach(groups, id: \.letter) { g in
                        Text(g.letter).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.accessoryDim)
                            .frame(height: 38, alignment: .bottom).padding(.bottom, 2).accessibilityAddTraits(.isHeader)
                        ForEach(g.tracks, id: \.offset) { i, t in
                            LibraryTrackRow(track: t, marked: local) { startPlaying(player, shown, at: i, from: "Tracks") }
                        }
                    }
                }
                if all.isEmpty { Text("No tracks yet.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20) }
            } else if let e = app.library.tracksError {
                PageError(message: e) { Task { await app.library.loadTracks(force: true) } }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .task { await app.library.loadTracks() }
        // A failed load tries again when the network comes back or the app is back online. The path can come
        // back while `offline` is still true, and the app can go offline with the path never dropping, so both count.
        .onChange(of: app.networkReturned) { retryIfFailed() }
        .onChange(of: app.offline) { _, off in if !off { retryIfFailed() } }
    }

    private func retryIfFailed() {
        guard app.library.tracksError != nil, !app.offline else { return }
        Task { await app.library.loadTracks(force: true) }
    }

    private func filtered(_ all: [Track]) -> [Track] {
        // A to Z, then # (names that don't start with a letter), as on Artists.
        let hashLast: (Track) -> Bool = { ArtistGroups.letter(sort == "artist" ? $0.artistLine : $0.title) == "#" }
        let sorted = sort == "artist"
            ? all.sorted { a, b in
                let c = a.artistLine.localizedStandardCompare(b.artistLine)
                return c == .orderedSame ? a.title.localizedStandardCompare(b.title) == .orderedAscending : c == .orderedAscending
            }
            : all
        let ordered = sorted.filter { !hashLast($0) } + sorted.filter(hashLast)
        let q = query.trimmingCharacters(in: .whitespaces)
        guard !q.isEmpty else { return ordered }
        return ordered.filter { $0.title.localizedStandardContains(q) || $0.artistLine.localizedStandardContains(q) || $0.album.name.localizedStandardContains(q) }
    }

    struct Group { let letter: String; let tracks: [(offset: Int, element: Track)] }

    /// Runs of the same first letter, keeping each track's index in the whole list (to start playback there).
    static func groups(_ tracks: [Track], by sort: String) -> [Group] {
        var out: [Group] = []
        for (i, t) in tracks.enumerated() {
            let l = ArtistGroups.letter(sort == "artist" ? t.artistLine : t.title)
            if out.last?.letter == l { out[out.count - 1] = Group(letter: l, tracks: out[out.count - 1].tracks + [(i, t)]) }
            else { out.append(Group(letter: l, tracks: [(i, t)])) }
        }
        return out
    }
}


// MARK: Recently played

typealias RecentlyPlayed = Components.Schemas.RecentlyPlayedDto

struct RecentlyPlayedView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @State private var items: [RecentlyPlayed]?
    @State private var error: String?

    var body: some View {
        CollectionPage(route: .recentlyPlayed, title: "Recently played") {
            ForEach(DayGroup.recent(items ?? [], date: \.lastPlayedAt), id: \.title) { g in
                CardSection(title: g.title) {
                    ForEach(g.items, id: \.id) { r in card(r) }
                }
            }
            if let error, items == nil {
                PageError(message: error) { self.error = nil; Task { await load() } }.padding(.top, 20)
            } else if items == nil {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            } else if items?.isEmpty == true {
                Text("Albums and playlists you play appear here.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20)
            }
        }
        .task { await load() }
    }

    private func card(_ r: RecentlyPlayed) -> some View {
        Button {
            app.path.append(r.kind == .playlist ? Route.userPlaylist(r.id) : Route.album(r.id))
        } label: {
            VStack(alignment: .leading, spacing: 0) {
                Group {
                    if r.kind == .playlist {
                        PlaylistArt(artworks: r.artworks).aspectRatio(1, contentMode: .fit)
                            .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    } else {
                        Cover(url: app.api?.url(r.artworks.first?.medium), radius: 12, cardShadow: true)
                    }
                }
                .padding(.bottom, 8)
                Text(r.name).font(.subheadline.weight(.semibold)).lineLimit(1)
                Text(r.subtitle).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
            }
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(r.name), \(r.subtitle)")
    }

    private func load() async {
        // Task 105: the first-load limit (4 s), then the page error.
        do { items = try await app.api?.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.recentlyPlayed(query: .init(limit: 60)).ok.body.json } }
        catch { if !Task.isCancelled { self.error = error.localizedDescription } }
        lighting?.lightPage(app.api?.url(items?.first?.artworks.first?.medium), in: section)
    }
}

// MARK: Recently added

struct RecentlyAddedView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent

    var body: some View {
        let albums = app.albums.filter { Self.added($0) != nil }
        CollectionPage(route: .recentlyAdded, title: "Recently added") {
            ForEach(DayGroup.added(Array(albums.prefix(120)), date: { Self.added($0) ?? .distantPast }), id: \.title) { g in
                CardSection(title: g.title) {
                    ForEach(g.items) { a in AlbumCard(album: a, tinted: true) }
                }
            }
            if albums.isEmpty { LibraryStatus().padding(.top, 20) }
        }
        .onAppear { lighting?.lightPage(app.api?.url(albums.first?.artworks?.medium), in: section) }
    }

    static func added(_ a: Album) -> Date? {
        a.createdAt
    }
}

/// A section title over a two-column grid of cards (Recently played, Recently added).
private struct CardSection<Cards: View>: View {
    let title: String
    @ViewBuilder let cards: () -> Cards
    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            Text(title).font(.title2.weight(.bold)).tracking(-0.3).accessibilityAddTraits(.isHeader)
                .padding(.bottom, 12)
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], alignment: .leading, spacing: 20) {
                cards()
            }
        }
        .padding(.top, 20)
    }
}

/// Date buckets, newest first.
struct DayGroup<Item> {
    let title: String
    var items: [Item]

    /// Today / Yesterday / Earlier.
    static func recent(_ items: [Item], date: (Item) -> Date, now: Date = .now) -> [DayGroup] {
        let cal = Calendar.current
        return bucket(items) { i in
            let d = date(i)
            return cal.isDate(d, inSameDayAs: now) ? "Today" : cal.isDateInYesterday(d) ? "Yesterday" : "Earlier"
        }
    }

    /// This week / Earlier this month / Earlier.
    static func added(_ items: [Item], date: (Item) -> Date, now: Date = .now) -> [DayGroup] {
        let cal = Calendar.current
        return bucket(items) { i in
            let d = date(i)
            if cal.isDate(d, equalTo: now, toGranularity: .weekOfYear) { return "This week" }
            if cal.isDate(d, equalTo: now, toGranularity: .month) { return "Earlier this month" }
            return "Earlier"
        }
    }

    private static func bucket(_ items: [Item], key: (Item) -> String) -> [DayGroup] {
        var out: [DayGroup] = []
        for i in items {
            let k = key(i)
            if let j = out.firstIndex(where: { $0.title == k }) { out[j].items.append(i) } else { out.append(DayGroup(title: k, items: [i])) }
        }
        return out
    }
}

// MARK: Every track, loaded once

/// /api/tracks, for the Tracks page and its count on the Playlists tab.
@MainActor @Observable
final class LibraryTracks {
    private(set) var tracks: [Track]?
    private(set) var tracksError: String?
    @ObservationIgnored weak var app: AppModel?
    /// Owned here, not by the page that asked: leaving the Playlists tab mustn't cancel it under the Tracks page.
    @ObservationIgnored private var loading: Task<Void, Never>?

    /// What the Tracks page shows: the server's list, or the downloaded tracks (by title) until it answers.
    var shown: [Track]? {
        if let tracks { return tracks }
        let local = app?.downloads.localTracks ?? []
        return local.isEmpty ? nil : local.sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
    }

    /// The whole library can be a large answer: it keeps the session's limits (10 s idle, 30 s in all) rather than
    /// the 4 s first-load limit, since the downloaded tracks show meanwhile.
    func loadTracks(force: Bool = false) async {
        guard let api = app?.api, force || tracks == nil else { return }
        if loading == nil || force {
            loading = Task {
                do {
                    var all = try await api.run { try await $0.tracks().ok.body.json }
                    #if DEBUG
                    // Performance runs: CORAL_DEBUG_TRACK_COPIES repeats the answer (new ids), for a library of saturn's size.
                    if let n = Int(ProcessInfo.processInfo.environment["CORAL_DEBUG_TRACK_COPIES"] ?? ""), n > 1 {
                        all = (0..<n).flatMap { c in all.map { t in var t = t; if c > 0 { t.id += "-\(c)" }; return t } }
                    }
                    #endif
                    tracks = all.map(Track.init).sorted { $0.title.localizedStandardCompare($1.title) == .orderedAscending }
                    tracksError = nil
                } catch { tracksError = error.localizedDescription }
                loading = nil
            }
        }
        await loading?.value
    }

    func reset() { loading?.cancel(); loading = nil; tracks = nil; tracksError = nil }
}

/// Favourites' three lists, loaded together under one time limit.
struct FavouriteLists: Sendable {
    let tracks: [Track]
    let albums: [Album]
    let artists: [ArtistListItem]
}
