import SwiftUI

struct GenresPage: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        LibraryShell(route: .genres, title: "Genres") {
            LazyVStack(spacing: 0) { ForEach(app.catalog.facets.lists.genres) { GroupRow(group: $0) } }
                .padding(.top, -8)
        }
    }
}

/// Every year with music, under its decade.
struct YearsPage: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize
    var body: some View {
        LibraryShell(route: .years, title: "Years") {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(app.catalog.facets.lists.decades) { d in
                    Text("\(String(d.id))s").font(.title3.weight(.semibold)).padding(.bottom, 12).accessibilityAddTraits(.isHeader)
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: typeSize.isAccessibilitySize ? 2 : 3), spacing: 16) {
                        ForEach(d.years) { YearCard(year: $0) }
                    }
                    .padding(.bottom, 28)
                }
            }
        }
    }
}

private struct YearCard: View {
    @Environment(AppModel.self) private var app
    let year: AlbumGroup
    var body: some View {
        Button { app.nav.path.append(.group(year.key, year.name)) } label: {
            VStack(alignment: .leading, spacing: 0) {
                Mosaic(artworks: year.artworks, size: .small)
                    .clipShape(RoundedRectangle(cornerRadius: 12, style: .continuous))
                    .overlay { RoundedRectangle(cornerRadius: 12, style: .continuous).strokeBorder(CoverEdge.color, lineWidth: 0.5) }
                    .padding(.bottom, 6)
                Text(year.name).font(.subheadline.weight(.semibold)).monospacedDigit()
                Text(year.countText).font(.footnote).monospacedDigit().foregroundStyle(Theme.dim).lineLimit(1)
            }
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel("\(year.name), \(year.countText)")
        .greyed(app.greyed(group: year.key))
    }
}

/// The albums of a genre or year, or the compilations: Play, Shuffle, then a grid or list.
struct AlbumGroupPage: View {
    @Environment(AppModel.self) private var app
    @AppStorage("libraryLayout") private var layout = "list"
    let key: GroupKey
    let name: String

    var body: some View {
        LibraryShell(route: .group(key, name), title: name, trailing: { LayoutSwitch() }) {
            if let g = app.catalog.facets.lists.group(key, name: name) {
                Text(g.countText).font(.subheadline).monospacedDigit().foregroundStyle(Theme.accessoryDim).padding(.top, -14)
                GroupPlayButtons(group: g).padding(.top, 14).padding(.bottom, layout == "grid" ? 20 : 8)
                AlbumCollection(albums: g.albums, grid: layout == "grid")
            }
        }
    }
}

/// Play and Shuffle. A server before 2.4 has no call for them, so online they are left out there.
struct GroupPlayButtons: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(\.dynamicTypeSize) private var typeSize
    let group: AlbumGroup
    var oldestFirst = false
    var body: some View {
        if app.catalog.facets.lists.canPlay || app.reachability.offline {
            let greyed = app.greyed(group: group.key)
            PlayShuffle(name: group.name, context: .group(group.key),
                        play: { app.groupPlay.start(group, oldestFirst: oldestFirst, shuffled: false, player: player) },
                        shuffle: { app.groupPlay.start(group, shuffled: true, player: player) },
                        fill: true, stacked: typeSize.isAccessibilitySize)
                .disabled(greyed).opacity(greyed ? 0.4 : 1)
        }
    }
}

struct AlbumCollection: View {
    let albums: [Album]
    let grid: Bool
    var body: some View {
        if grid {
            LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                ForEach(albums) { AlbumCard(album: $0, tinted: true) }
            }
        } else {
            LazyVStack(spacing: 0) { ForEach(albums) { AlbumListRow(album: $0) } }
        }
    }
}

/// The albums on this phone; the button opens Settings › Downloads.
struct DownloadedPage: View {
    @Environment(AppModel.self) private var app
    @DownloadedOnly("albumsDownloadedOnly") private var albumsDownloadedOnly
    @AppStorage("libraryLayout") private var layout = "list"
    var body: some View {
        let albums = app.catalog.albumOrder.albums(.added, downloaded: app.downloads.localAlbums)
        LibraryShell(route: .downloaded, title: "Downloads", trailing: {
            HStack(spacing: 4) {
                Button { settings() } label: { Image(systemName: "gearshape").font(.system(size: 18, weight: .medium)).frame(width: 44, height: 44) }
                    .buttonStyle(IconButtonStyle()).accessibilityLabel("Download settings")
                if !albums.isEmpty { LayoutSwitch() }
            }
        }) {
            if albums.isEmpty {
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Show all albums") {
                    albumsDownloadedOnly = false
                    app.nav.path = [.albums]
                }
            } else {
                AlbumCollection(albums: albums, grid: layout == "grid")
            }
        }
    }
    private func settings() { app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true }
}
