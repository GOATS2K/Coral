import SwiftUI

/// Search: Recent while the field is empty; then All / Songs / Albums / Artists over the results, with a Top
/// result card, Songs (See all), Artists and Albums; one plain message when nothing matches. The server ranks the
/// results and picks the top result; each chip pages its own list.
struct SearchView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var query = ""
    @State private var result: SearchResult?
    @State private var error: String?
    @State private var filter = Filter.all
    @State private var page = SearchPage()
    /// "Downloaded only": remembered on its own, like each library tab's.
    @DownloadedOnly("searchDownloadedOnly") private var downloadedOnly
    @State private var recent = RecentSearches.load()
    @FocusState private var focused: Bool

    enum Filter: String, CaseIterable { case all = "All", songs = "Tracks", albums = "Albums", artists = "Artists" }

    private var term: String { query.trimmingCharacters(in: .whitespaces) }

    var body: some View {
        VStack(spacing: 0) {
            searchBar
            ScrollView {
                content.padding(.horizontal, 16).padding(.bottom, 140)
            }
            .scrollDismissesKeyboard(.immediately)
        }
        .foregroundStyle(Theme.fg)
        .background { AppBackground(active: true).ignoresSafeArea() }
        .toolbar(.hidden, for: .navigationBar)
        .onAppear { focused = true }
        // A track menu's Go to album / Go to artist pushes onto search's (stackless) path; leave search
        // so the page opens on the section's stack, as results do.
        .onChange(of: app.stacks[.search]!.routes.count) { _, n in if n > 0, app.searchOpen { close() } }
        .task(id: "\(query) \(app.offline)") { await search() }
        .onChange(of: term) { _, t in if t.isEmpty { filter = .all } }
        .onChange(of: filter) { page = SearchPage() }
    }

    // MARK: Bar

    private var searchBar: some View {
        HStack(spacing: 12) {
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 16, weight: .medium)).foregroundStyle(Theme.accessoryDim)
                TextField("Artists, albums, tracks", text: $query, prompt: Text("Artists, albums, tracks").foregroundStyle(Theme.accessoryDim))
                    .font(.body)
                    .focused($focused)
                    .submitLabel(.search)
                    .autocorrectionDisabled()
                    .textInputAutocapitalization(.never)
                if !query.isEmpty {
                    Button { query = "" } label: {
                        Image(systemName: "xmark").font(.system(size: 13, weight: .semibold)).frame(width: 28, height: 28)
                    }
                    .frame(width: 44, height: 44).contentShape(Rectangle())
                    .padding(.trailing, -8)
                    .accessibilityLabel("Clear search")
                }
            }
            .padding(.leading, 12).padding(.trailing, 8)
            .padding(.vertical, 4).frame(minHeight: 40)
            .background(LgGlass())
            Button("Cancel") { close() }
                .font(.body).foregroundStyle(accent.coral).frame(height: 44)
        }
        // The field's top sits 8pt under the safe area on every device (the 44pt row centres the 40pt
        // field, so 6pt here); Cancel stays centred on it, and the content keeps its gap below.
        .padding(.horizontal, 16).padding(.top, 6).padding(.bottom, 8)
    }

    // MARK: Content

    @ViewBuilder private var content: some View {
        if term.isEmpty {
            recentList
        } else if let error {
            message(error, nil)
        } else if let r = result {
            if r.artists.isEmpty && r.albums.isEmpty && r.tracks.isEmpty {
                message("No results for “\(term)”", "Check the spelling, or try an artist, album or track name.")
            } else {
                let k = kept(r)
                VStack(alignment: .leading, spacing: 0) {
                    pills.padding(.top, 8).padding(.bottom, app.offline ? 4 : 16)
                    if app.offline {
                        // Offline: the Offline pill alone under the filters; VoiceOver says what it means.
                        OfflinePill(label: "Offline. Only downloaded music plays.").padding(.bottom, 8)
                    }
                    if k.artists.isEmpty && k.albums.isEmpty && k.tracks.isEmpty {
                        // Nothing downloaded: 120pt under the scopes, counting the pills' 16pt bottom padding. The scopes and the filled toggle stay, so it can be turned off.
                        DownloadedOnlyEmpty(title: "Nothing downloaded matches “\(term)”", action: "Show everything", top: app.offline ? 120 : 104) { downloadedOnly = false }
                    } else {
                        results(k)
                    }
                }
            }
        } else {
            Spinner().frame(maxWidth: .infinity).padding(.top, 40)
        }
    }

    private var pills: some View {
        let light = scheme == .light
        return HStack(spacing: 8) {
            ForEach(Filter.allCases, id: \.self) { f in
                let on = filter == f
                Button { filter = f } label: {
                    Text(f.rawValue).font(.subheadline.weight(on ? .semibold : .regular))
                        .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                        .padding(.horizontal, 14).padding(.vertical, 4).frame(minHeight: 32)
                        .background(Capsule().fill(on ? AnyShapeStyle(accent.coral) : AnyShapeStyle(SettingsColor.tile)))
                        .frame(height: 44).contentShape(Rectangle())
                }
                .buttonStyle(PressStyle())
                .accessibilityAddTraits(on ? .isSelected : [])
            }
            // After the scopes, behind a hairline, a 32pt "Downloaded only" toggle.
            (light ? Color(UIColor(hex: 0x111821, alpha: 0.16)) : Color.white.opacity(0.24)).frame(width: 0.5, height: 20).padding(.horizontal, 2)
                .accessibilityHidden(true)
            Button { downloadedOnly.toggle() } label: {
                Image(systemName: "arrow.down.to.line").font(.system(size: 16, weight: .semibold))
                    .foregroundStyle(downloadedOnly ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                    .frame(width: 32, height: 32)
                    .background(Circle().fill(downloadedOnly ? AnyShapeStyle(accent.coral) : AnyShapeStyle(SettingsColor.tile)))
                    .frame(width: 44, height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .padding(.horizontal, -6)
            .accessibilityLabel("Downloaded only")
            .accessibilityAddTraits(downloadedOnly ? .isSelected : [])
        }
        .padding(.vertical, -6)
    }

    /// With the filter on, only what has files on the phone (the top result too).
    private func kept(_ r: SearchResult) -> SearchResult {
        guard downloadedOnly else { return r }
        var r = r
        let ids = app.downloadedArtistIds
        r.artists = r.artists.filter { ids.contains($0.id) }
        r.albums = r.albums.filter { app.hasFiles(album: $0.id) }
        r.tracks = r.tracks.filter { app.hasFiles(track: $0.id) }
        if let t = TopResult.pick(r), !keeps(t) { r.topResult = nil }
        return r
    }

    private func keeps(_ t: TopResult) -> Bool {
        switch t.target {
        case .artist(let a): app.hasFiles(artist: a.id)
        case .album(let a): app.hasFiles(album: a.id)
        case .song(let s): app.hasFiles(track: s.id)
        }
    }

    @ViewBuilder private func results(_ r: SearchResult) -> some View {
        let tracks = r.tracks.map(Track.init)
        switch filter {
        case .all:
            let top = TopResult.pick(r)
            VStack(alignment: .leading, spacing: 0) {
                if let top {
                    header("Top result")
                    topCard(top)
                }
                let songs = tracks.filter { top?.id != $0.id }
                if !songs.isEmpty {
                    header("Tracks", seeAll: songs.count > 3 ? { filter = .songs } : nil).padding(.top, 16)
                    songRows(Array(songs.prefix(3)), all: songs)
                }
                let artists = r.artists.filter { top?.id != $0.id }
                if !artists.isEmpty {
                    header("Artists").padding(.top, 16)
                    ForEach(artists.prefix(3)) { artistRow($0) }
                }
                let albums = r.albums.filter { top?.id != $0.id }
                if !albums.isEmpty {
                    header("Albums").padding(.top, 16)
                    ScrollView(.horizontal, showsIndicators: false) {
                        LazyHStack(alignment: .top, spacing: 14) {
                            ForEach(albums) { a in AlbumCard(album: a, width: 140).simultaneousGesture(TapGesture().onEnded { opened(.album(a)) }) }
                        }
                        .padding(.horizontal, 16).padding(.vertical, 20)
                    }
                    .padding(.horizontal, -16).padding(.vertical, -20)
                }
            }
        case .songs:
            let songs = page.tracks.filter { !downloadedOnly || app.hasFiles(track: $0.id) }.map(Track.init)
            songRows(songs, all: songs)
            more
        case .albums:
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                ForEach(page.albums.filter { !downloadedOnly || app.hasFiles(album: $0.id) }) { a in AlbumCard(album: a).simultaneousGesture(TapGesture().onEnded { opened(.album(a)) }) }
            }
            more
        case .artists:
            let ids = downloadedOnly ? app.downloadedArtistIds : []
            ForEach(page.artists.filter { !downloadedOnly || ids.contains($0.id) }) { artistRow($0) }
            more
        }
    }

    private func header(_ title: String, seeAll: (() -> Void)? = nil) -> some View {
        HStack(alignment: .firstTextBaseline) {
            Text(title).font(.title2.weight(.bold)).accessibilityAddTraits(.isHeader)
            Spacer()
            if let seeAll {
                Button("See all", action: seeAll).font(.subheadline).foregroundStyle(accent.coral)
                    .accessibilityLabel("See all tracks")
            }
        }
        .padding(.bottom, 6)
    }

    // MARK: Rows

    private func topCard(_ top: TopResult) -> some View {
        let light = scheme == .light
        return Button { open(top) } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(topArtwork(top)?.medium), radius: top.round ? 36 : 8, circle: top.round).frame(width: 72, height: 72)
                VStack(alignment: .leading, spacing: 0) {
                    highlight(top.title, term, accent.coral).font(.title3.weight(.bold)).lineLimit(2)
                    Text(top.kind).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                }
                Spacer(minLength: 0)
            }
            .padding(12)
            .frame(maxWidth: .infinity, minHeight: 96, alignment: .leading)
            .background(RoundedRectangle(cornerRadius: 16, style: .continuous)
                .fill(light ? Color(UIColor(hex: 0x111821)).opacity(0.05) : Color.white.opacity(0.07)))
            .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous)
                .strokeBorder(light ? AnyShapeStyle(LinearGradient(colors: [.white.opacity(0.5), .clear], startPoint: .top, endPoint: .init(x: 0.5, y: 0.05)))
                                    : AnyShapeStyle(Color.white.opacity(0.1)), lineWidth: 1))
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("Top result: \(top.title), \(top.kind)")
        .greyed(greyed(top))
    }

    /// Offline, results with no files on the phone are greyed.
    private func greyed(_ top: TopResult) -> Bool {
        switch top.target {
        case .artist(let a): app.greyed(artist: a.id)
        case .album(let a): app.greyed(album: a.id)
        case .song(let t): app.greyed(track: t.id)
        }
    }

    private func topArtwork(_ top: TopResult) -> Artwork? {
        switch top.target {
        case .artist(let a): app.artistCover(a.id)
        case .album(let a): a.artworks ?? app.artwork(a.id)
        case .song(let t): app.artwork(t.album.id)
        }
    }

    private func songRows(_ songs: [Track], all: [Track]) -> some View {
        ForEach(songs) { t in
            SearchSongRow(track: t, last: t.id == songs.last?.id, term: term) {
                remember(.song(t))
                if app.explainGreyed(t) { return }
                player.play(tracks: all, at: all.firstIndex { $0.id == t.id } ?? 0, from: "Search")
            }
        }
    }

    private func artistRow(_ a: ArtistRef) -> some View {
        Button { opened(.artist(a)) } label: {
            SearchRow(art: app.api?.url(app.artistCover(a.id)?.small), round: true, title: highlight(a.name, term, accent.coral), subtitle: "Artist") {
                Image(systemName: "chevron.right").font(.footnote.weight(.semibold)).foregroundStyle(Theme.accessoryDim)
            }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(a.name), Artist")
        .greyed(app.greyed(artist: a.id))
    }

    private var recentList: some View {
        VStack(alignment: .leading, spacing: 0) {
            if !recent.items.isEmpty {
                HStack(alignment: .firstTextBaseline) {
                    Text("Recent").font(.title2.weight(.bold)).accessibilityAddTraits(.isHeader)
                    Spacer()
                    Button("Clear") { recent.items = []; recent.save() }.font(.subheadline).foregroundStyle(accent.coral)
                        .accessibilityLabel("Clear recent searches")
                }
                .padding(.top, 16).padding(.bottom, 6)
                ForEach(recent.items) { item in
                    HStack(spacing: 0) {
                        Button { openRecent(item) } label: {
                            SearchRow(art: app.api?.url(artwork(item)?.small), round: item.kind == .artist,
                                      title: Text(item.title), subtitle: item.subtitle) { EmptyView() }
                        }
                        .buttonStyle(RowStyle())
                        Button { recent.items.removeAll { $0.id == item.id }; recent.save() } label: {
                            Image(systemName: "xmark").font(.system(size: 15, weight: .medium)).foregroundStyle(Theme.accessoryDim)
                                .frame(width: 44, height: 44)
                        }
                        .padding(.trailing, -10)
                        .accessibilityLabel("Remove \(item.title) from recent")
                    }
                    .overlay(alignment: .bottom) { if item.id != recent.items.last?.id { Hairline() } }
                }
            }
        }
    }

    /// Nothing found: a 44pt magnifier over the title and hint, centred, 156pt below the bar.
    private func message(_ title: String, _ detail: String?) -> some View {
        VStack(spacing: 0) {
            Image(systemName: "magnifyingglass").font(.system(size: 40, weight: .light)).foregroundStyle(Theme.accessoryDim)
                .frame(width: 44, height: 44).accessibilityHidden(true)
            Text(title).font(.title2.weight(.bold)).padding(.top, 12)
            if let detail { Text(detail).font(.body).foregroundStyle(Theme.accessoryDim).padding(.top, 8) }
        }
        .multilineTextAlignment(.center)
        .padding(.top, 156)
        .frame(maxWidth: .infinity)
    }

    // MARK: Opening things

    private func open(_ top: TopResult) {
        switch top.target {
        case .artist(let a): opened(.artist(a))
        case .album(let a): app.path.append(.album(a.id)); opened(.album(a))
        case .song(let t):
            remember(.song(t))
            player.play(tracks: [t], from: "Search")
        }
    }

    /// Album cards push their own route; artists and the top result push theirs here. Either way: remember it, close.
    private func opened(_ target: TopResult.Target) {
        remember(target)
        if case .artist(let a) = target { app.path.append(.artist(a.id, a.name)) }
        close()
    }

    private func openRecent(_ item: RecentSearches.Item) {
        switch item.kind {
        case .artist: app.path.append(.artist(item.id, item.title)); close()
        case .album: app.path.append(.album(item.id)); close()
        case .song:
            Task {
                guard let api = app.api,
                      let album = try? await api.run({ try await $0.album(path: .init(albumId: item.albumId ?? "")).ok.body.json }),
                      let t = album.tracks.first(where: { $0.id == item.id }) else { return }
                player.play(tracks: [t], from: "Search")
            }
        }
    }

    private func remember(_ target: TopResult.Target) {
        recent.add(target)
    }

    private func artwork(_ item: RecentSearches.Item) -> Artwork? {
        switch item.kind {
        case .artist: app.artistCover(item.id)
        case .album: app.artwork(item.id)
        case .song: item.albumId.flatMap { app.artwork($0) }
        }
    }

    /// Leaves search for the section it came from. A page opened from a result was pushed while search was the
    /// selected tab, which has no stack of its own: it moves onto the section's stack.
    private func close() {
        focused = false
        let opened = app.stacks[.search]!.routes
        app.stacks[.search]!.routes = []
        app.searchOpen = false
        app.path += opened
    }

    /// The chips page their own list from the server (type=Tracks/Albums/Artists), 100 at a time.
    private var more: some View {
        Group {
            if page.hasMore {
                Spinner().frame(maxWidth: .infinity).padding(.vertical, 20)
                    // Keyed by the list too: a new query or chip starts its own load, even at the same offset.
                    .task(id: "\(page.list) \(page.offset)") { await loadPage() }
            }
        }
    }

    private func loadPage() async {
        if app.offline {
            // The saved library is searched whole; there's no next page.
            let r = app.offlineLibrary.search(term)
            page.tracks = r.tracks; page.albums = r.albums; page.artists = r.artists
            page.hasMore = false
            return
        }
        // Every query and chip has a new page, so a page with nothing to load stops its spinner.
        guard !term.isEmpty, filter != .all, let api = app.api else { page.hasMore = false; return }
        let type: Components.Schemas.SearchType = switch filter {
        case .songs: .tracks
        case .albums: .albums
        case .artists: .artists
        case .all: .all
        }
        let list = page.list, offset = page.offset, query = term
        let res = try? await api.run({ try await $0.search(query: .init(query: query, offset: Int32(offset), limit: 100, _type: type)).ok.body.json })
        guard !Task.isCancelled else { return }
        page.take(res, list: list, offset: offset)
    }

    private func search() async {
        page = SearchPage()
        guard !term.isEmpty, let api = app.api else { result = nil; return }
        if app.offline {
            // Offline, search the library saved on the phone.
            result = app.offlineLibrary.search(term)
            error = nil
            return
        }
        try? await Task.sleep(for: .milliseconds(220))
        guard !Task.isCancelled else { return }
        do {
            let res = try await api.run { try await $0.search(query: .init(query: term, limit: 20, _type: .all)).ok.body.json }
            guard !Task.isCancelled else { return }
            result = res.data
            error = nil
        } catch {
            if !Task.isCancelled { self.error = error.localizedDescription }
        }
    }
}

/// One chip's list, filled page by page.
struct SearchPage {
    var tracks: [Components.Schemas.TrackDto] = []
    var albums: [Album] = []
    var artists: [ArtistRef] = []
    var offset = 0
    var hasMore = true
    /// New for each query and chip. A load checks it after its request, so an answer for another list is dropped.
    let list = UUID()

    /// A load's answer for `list` at `offset` (nil: the request failed). An answer for an older list or offset (a
    /// query or chip that changed while it ran) leaves the page alone.
    mutating func take(_ res: Components.Schemas.SearchResultPaginatedCustomData?, list: UUID, offset: Int) {
        guard list == self.list, offset == self.offset else { return }
        guard let res else { hasMore = false; return }
        tracks += res.data.tracks
        albums += res.data.albums
        artists += res.data.artists
        self.offset = offset + 100
        hasMore = res.availableRecords > 0 && res.resultCount > 0
    }
}

/// The Top result card's item, as the server ranks it.
struct TopResult {
    enum Target { case artist(ArtistRef), album(Album), song(Track) }
    let target: Target

    static func pick(_ r: SearchResult) -> TopResult? {
        guard let t = r.topResult else { return nil }
        return switch t.kind {
        case .artist: t.artist.map { TopResult(target: .artist($0)) }
        case .album: t.album.map { TopResult(target: .album($0)) }
        case .track: t.track.map { TopResult(target: .song(Track($0))) }
        }
    }

    var id: String {
        switch target { case .artist(let a): a.id; case .album(let a): a.id; case .song(let t): t.id }
    }
    var title: String {
        switch target { case .artist(let a): a.name; case .album(let a): a.name; case .song(let t): t.title }
    }
    /// "Artist" alone: the API has no release count.
    var kind: String {
        switch target { case .artist: "Artist"; case .album(let a): "Album · \(a.artistLine)"; case .song(let t): "Track · \(t.artistLine)" }
    }
    var round: Bool { if case .artist = target { true } else { false } }
}

/// Recent searches: what was opened from search, newest first, ten at most.
struct RecentSearches {
    enum Kind: String, Codable { case artist, album, song }
    struct Item: Codable, Identifiable, Equatable {
        let kind: Kind
        let id: String
        let title: String
        let subtitle: String
        var albumId: String?
    }
    var items: [Item]

    static func load() -> RecentSearches {
        RecentSearches(items: (UserDefaults.standard.data(forKey: "recentSearches").flatMap { try? JSONDecoder().decode([Item].self, from: $0) }) ?? [])
    }
    func save() {
        if let d = try? JSONEncoder().encode(items) { UserDefaults.standard.set(d, forKey: "recentSearches") }
    }
    mutating func add(_ t: TopResult.Target) {
        let item: Item = switch t {
        case .artist(let a): Item(kind: .artist, id: a.id, title: a.name, subtitle: "Artist")
        case .album(let a): Item(kind: .album, id: a.id, title: a.name, subtitle: "Album · \(a.artistLine)", albumId: a.id)
        case .song(let s): Item(kind: .song, id: s.id, title: s.title, subtitle: "Track · \(s.artistLine)", albumId: s.album.id)
        }
        items.removeAll { $0.id == item.id }
        items.insert(item, at: 0)
        items = Array(items.prefix(10))
        save()
    }
}

/// 60pt row: 44pt cover (round for artists), 16pt title, 13pt subtitle, then a trailing accessory.
private struct SearchRow<Accessory: View>: View {
    let art: URL?
    var round = false
    let title: Text
    let subtitle: String
    @ViewBuilder let accessory: Accessory
    var body: some View {
        HStack(spacing: 12) {
            Cover(url: art, radius: round ? 22 : 6, circle: round).frame(width: 44, height: 44)
            VStack(alignment: .leading, spacing: 0) {
                title.font(.callout).lineLimit(1)
                Text(subtitle).font(.footnote).foregroundStyle(Theme.accessoryDim).lineLimit(1)
            }
            Spacer(minLength: 8)
            accessory
        }
        .padding(.vertical, 6).frame(minHeight: 60)
        .contentShape(Rectangle())
    }
}

/// A song result: cover, title, artists only (no "Song ·"), and the shared ··· track menu.
private struct SearchSongRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let track: Track
    var last = false
    let term: String
    let play: () -> Void

    var body: some View {
        HStack(spacing: 4) {
            Button(action: play) {
                SearchRow(art: app.api?.url(app.artwork(track.album.id)?.small), title: highlight(track.title, term, accent.coral),
                          subtitle: track.artistLine) { EmptyView() }
            }
            .buttonStyle(RowStyle())
            .accessibilityLabel("\(track.title), \(track.artistLine)")
            Menu {
                TrackMenuItems(track: track)
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(Theme.accessoryDim)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            // The menu's icons in the text colour, like every other track menu.
            .tint(Theme.fg)
            .padding(.trailing, -12)
            .accessibilityLabel("More options for \(track.title)")
        }
        // No line under the section's last row. Offline, the line greys with its row.
        .overlay(alignment: .bottom) { if !last { Hairline() } }
        .greyed(app.greyed(track: track.id))
    }
}
