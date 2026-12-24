import SwiftUI

/// The Library tab's overview: four tiles, the labels, then the smaller ways in.
struct LibraryPage: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize

    var body: some View {
        VStack(alignment: .leading, spacing: 28) {
            if app.catalog.albums.isEmpty {
                LibraryStatus()
            } else {
                LibraryTiles(columns: typeSize.isAccessibilitySize ? 1 : 2)
                LabelShelf()
            }
            // An empty library has nothing to list.
            if !app.catalog.albums.isEmpty { LibraryRows() }
        }
        .task(id: app.catalog.albums.count) { await app.facets.update(albums: app.catalog.albums) }
        .task(id: app.library.source) {
            await app.library.loadTracks()
            await app.facets.update(tracks: app.library.tracks)
        }
        .task { if app.playlists.favourites == nil { await app.playlists.load() } }
    }
}

// MARK: Tiles

private struct LibraryTiles: View {
    @Environment(AppModel.self) private var app
    let columns: Int

    var body: some View {
        let l = app.facets.lists
        LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: columns), spacing: 12) {
            LibraryTile(route: .albums, title: "Albums", count: app.catalog.albums.count, art: l.albumArt)
            LibraryTile(route: .artists, title: "Artists", count: app.catalog.artists.count, art: artistArt, round: true)
            LibraryTile(route: .tracks, title: "Tracks", count: app.library.tracks?.count, art: l.trackArt)
            LibraryTile(route: .mixes, title: "Mixes", count: app.facets.mixes?.count,
                        art: (app.facets.mixes ?? []).prefix(12).compactMap { app.catalog.artwork($0.album.id) }.uniqued().prefix(3).map { $0 })
        }
    }

    /// The artists played most on this phone, else the first with a picture.
    private var artistArt: [Artwork] {
        let ranked = app.listening.rankedArtists.prefix(12).compactMap { app.catalog.artistIndex.byId[$0]?.cover }
        return Array((ranked + app.catalog.artists.lazy.filter { $0.albums.count > 2 }.compactMap(\.cover).prefix(6)).uniqued().prefix(3))
    }
}

/// A glass tile: the name and count, and three covers fanned out in the corner.
private struct LibraryTile: View {
    @Environment(AppModel.self) private var app
    let route: Route
    let title: String
    let count: Int?
    let art: [Artwork]
    var round = false

    var body: some View {
        Button { app.nav.path.append(route) } label: {
            VStack(alignment: .leading, spacing: 1) {
                Text(title).font(.headline)
                // Keeps its line while the count loads.
                Text(count.map { $0.formatted() } ?? " ").font(.subheadline).monospacedDigit().foregroundStyle(Theme.dim)
                Spacer(minLength: 0)
            }
            .padding(14)
            .frame(maxWidth: .infinity, minHeight: 124, alignment: .topLeading)
            .overlay(alignment: .bottomTrailing) { CoverFan(art: art, round: round) }
            .glass(radius: 16)
            .clipShape(RoundedRectangle(cornerRadius: 16, style: .continuous))
            .contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(count.map { "\(title), \($0.formatted())" } ?? title)
        .accessibilityAddTraits(.isButton)
        .accessibilityIdentifier("library-\(title.lowercased())")
    }
}

private struct CoverFan: View {
    @Environment(AppModel.self) private var app
    let art: [Artwork]
    let round: Bool

    var body: some View {
        ZStack {
            // The front cover is the first one, on the right.
            ForEach(Array(art.enumerated().reversed()), id: \.offset) { i, a in
                Cover(url: app.api?.url(a.small), radius: 8, circle: round)
                    .frame(width: round ? 54 : 64, height: round ? 54 : 64)
                    .shadow(color: .black.opacity(0.28), radius: 5, y: 3)
                    .rotationEffect(.degrees(round ? 0 : Double(i) * -9 + 6), anchor: .bottomTrailing)
                    .offset(x: CGFloat(i) * (round ? -34 : -30))
            }
        }
        .padding(.trailing, round ? 12 : 4).padding(.bottom, round ? 12 : -10)
        .accessibilityHidden(true)
    }
}

// MARK: Labels

private struct LabelShelf: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent

    var body: some View {
        let labels = app.facets.lists.labels
        if !labels.isEmpty {
            VStack(alignment: .leading, spacing: 0) {
                HStack(alignment: .firstTextBaseline) {
                    Text("Labels").font(.title2.weight(.bold)).tracking(-0.2).accessibilityAddTraits(.isHeader)
                    Spacer()
                    Button("See all \(labels.count.formatted())") { app.nav.path.append(.labels) }
                        .font(.body).foregroundStyle(accent.litText)
                        .accessibilityLabel("See all \(labels.count) labels")
                        .accessibilityIdentifier("library-labels")
                }
                .padding(.bottom, 12)
                ScrollView(.horizontal, showsIndicators: false) {
                    LazyHStack(alignment: .top, spacing: 12) {
                        ForEach(shelf(labels)) { LabelCard(label: $0) }
                    }
                    .scrollTargetLayout()
                    .padding(.horizontal, 16).padding(.vertical, 20)
                }
                .scrollTargetBehavior(.viewAligned)
                .padding(.horizontal, -16).padding(.vertical, -20)
            }
        }
    }

    /// The 20 biggest; offline, the ones with music on the phone come first.
    private func shelf(_ labels: [AlbumGroup]) -> [AlbumGroup] {
        guard app.reachability.offline else { return Array(labels.prefix(20)) }
        return Array((labels.filter { !app.greyed(group: $0) } + labels.filter { app.greyed(group: $0) }).prefix(20))
    }
}

private struct LabelCard: View {
    @Environment(AppModel.self) private var app
    let label: AlbumGroup
    var body: some View {
        Button { app.nav.path.append(.label(label.name)) } label: {
            VStack(alignment: .leading, spacing: 0) {
                GroupArt(artworks: label.artworks, size: 132, radius: 12)
                    .modifier(CardShadow(enabled: !label.artworks.isEmpty))
                    .padding(.bottom, 8)
                Text(label.name).font(.subheadline.weight(.semibold)).lineLimit(1)
                Text(label.countText).font(.footnote).foregroundStyle(Theme.dim).lineLimit(1)
            }
            .frame(width: 132, alignment: .leading)
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(label.name), \(label.countText)")
        .greyed(app.greyed(group: label))
    }
}

/// A 2×2 mosaic, or the first cover when there are fewer than four.
struct GroupArt: View {
    let artworks: [Artwork]
    let size: CGFloat
    let radius: CGFloat
    var body: some View {
        Mosaic(artworks: artworks, size: .small)
            .frame(width: size, height: size)
            .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
            .overlay { RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(CoverEdge.color, lineWidth: 0.5) }
    }
}

extension AppModel {
    /// Offline, a label, genre or year with nothing on the phone.
    func greyed(group: AlbumGroup) -> Bool { reachability.offline && !group.albums.contains { downloads.hasAlbum($0.id) } }
}

extension Sequence where Element == Artwork {
    func uniqued() -> [Artwork] {
        var seen = Set<String>()
        return filter { seen.insert($0.small).inserted }
    }
}

// MARK: Rows

private struct LibraryRows: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        let l = app.facets.lists
        let downloads = app.downloads.localAlbums.count
        VStack(spacing: 0) {
            if !l.compilations.isEmpty {
                LibraryRow(route: .compilations, title: "Compilations", detail: plural(l.compilations.count, "album"), art: l.compilations.lazy.compactMap(\.artworks).first)
            }
            if !l.genres.isEmpty {
                LibraryRow(route: .genres, title: "Genres", detail: plural(l.genres.count, "genre"), symbol: "guitars")
            }
            if let newest = l.years.first, let oldest = l.years.last {
                LibraryRow(route: .years, title: "Years", detail: newest.name == oldest.name ? newest.name : "\(oldest.name) to \(newest.name)", symbol: "calendar")
            }
            LibraryRow(route: .playlist, title: "Favourites", detail: favourites, symbol: "heart")
            LibraryRow(route: .recentlyPlayed, title: "Recently played", detail: lastPlayed?.name, art: lastPlayed?.artworks, symbol: "clock")
                .greyed(app.reachability.offline && !app.listening.history.songInfo.keys.contains { app.hasFiles(track: $0) })
            LibraryRow(route: .downloaded, title: "Downloads", detail: downloads == 0 ? "Nothing on this iPhone" : plural(downloads, "album"),
                       symbol: "arrow.down.to.line", last: true)
        }
    }

    private var favourites: String? {
        app.playlists.favourites.map { f in
            let t = [(f.tracks, "track"), (f.albums, "album"), (f.artists, "artist")].filter { $0.0 > 0 }
                .map { plural(Int($0.0), $0.1) }.joined(separator: " · ")
            return t.isEmpty ? "None yet" : t
        }
    }

    private var lastPlayed: Album? { app.listening.lastAlbum.flatMap { app.catalog.albumsById[$0] } }
}

private struct LibraryRow: View {
    @Environment(AppModel.self) private var app
    @Environment(\.colorScheme) private var scheme
    let route: Route
    let title: String
    var detail: String? = nil
    var art: Artwork? = nil
    var symbol = "music.note"
    var last = false

    var body: some View {
        Button { app.nav.path.append(route) } label: {
            HStack(spacing: 12) {
                if let art {
                    Cover(url: app.api?.url(art.small), radius: 8).frame(width: 44, height: 44)
                } else {
                    Image(systemName: symbol).font(.system(size: 20)).foregroundStyle(Theme.fg)
                        .frame(width: 44, height: 44)
                        .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(PagePill.fill(scheme == .light)))
                }
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.body)
                    if let detail, !detail.isEmpty {
                        Text(detail).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                    }
                }
                Spacer(minLength: 8)
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { if !last { Hairline() } }
        }
        .buttonStyle(RowStyle())
        .accessibilityElement(children: .combine)
        .accessibilityIdentifier("library-row-\(title.lowercased())")
    }
}
