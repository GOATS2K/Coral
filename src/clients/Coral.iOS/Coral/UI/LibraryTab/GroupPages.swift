import SwiftUI

struct GenresPage: View {
    @Environment(AppModel.self) private var app
    var body: some View {
        LibraryShell(route: .genres, title: "Genres") {
            LazyVStack(spacing: 0) { ForEach(app.facets.lists.genres) { GroupRow(group: $0, route: .genre($0.name)) } }
                .padding(.top, -8)
        }
    }
}

/// Every year with music, under its decade.
struct YearsPage: View {
    @Environment(AppModel.self) private var app
    @Environment(\.dynamicTypeSize) private var typeSize
    var body: some View {
        let decades = Dictionary(grouping: app.facets.lists.years) { (Int($0.name) ?? 0) / 10 * 10 }
        LibraryShell(route: .years, title: "Years") {
            LazyVStack(alignment: .leading, spacing: 0) {
                ForEach(decades.keys.sorted(by: >), id: \.self) { d in
                    Text("\(String(d))s").font(.title3.weight(.semibold)).padding(.bottom, 12).accessibilityAddTraits(.isHeader)
                    LazyVGrid(columns: Array(repeating: GridItem(.flexible(), spacing: 12), count: typeSize.isAccessibilitySize ? 2 : 3), spacing: 16) {
                        ForEach(decades[d]!) { YearCard(year: $0) }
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
        Button { app.nav.path.append(.year(year.name)) } label: {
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
        .greyed(app.greyed(group: year))
    }
}

/// The albums of a genre or year, or the compilations: Play, Shuffle, then a grid or list.
struct AlbumGroupPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @AppStorage("libraryLayout") private var layout = "list"
    let route: Route
    let name: String

    private var group: AlbumGroup? {
        switch route {
        case .genre(let n): app.facets.genre(n)
        case .year(let n): app.facets.year(n)
        case .compilations: AlbumGroup(name: name, albums: app.facets.lists.compilations, artworks: [])
        default: nil
        }
    }

    var body: some View {
        let g = group
        LibraryShell(route: route, title: name, trailing: { LayoutSwitch() }) {
            if let g {
                Text(g.countText).font(.subheadline).monospacedDigit().foregroundStyle(Theme.accessoryDim).padding(.top, -14)
                PlayShuffle(name: name, play: { play(g, shuffled: false) }, shuffle: { play(g, shuffled: true) }, fill: true)
                    .disabled(app.greyed(group: g)).opacity(app.greyed(group: g) ? 0.4 : 1)
                    .padding(.top, 14).padding(.bottom, layout == "grid" ? 20 : 8)
                AlbumCollection(albums: g.albums, grid: layout == "grid")
            }
        }
    }

    private func play(_ g: AlbumGroup, shuffled: Bool) { Task { await app.play(g.albums, shuffled: shuffled, from: name, player: player) } }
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
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Show all albums") { app.nav.path = [.albums] }
            } else {
                AlbumCollection(albums: albums, grid: layout == "grid")
            }
        }
    }
    private func settings() { app.nav.settingsOpensDownloads = true; app.nav.accountOpen = true }
}

/// Long tracks: DJ mixes, live sets, radio shows.
struct MixesPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    var body: some View {
        let mixes = app.facets.mixes
        LibraryShell(route: .mixes, title: "Mixes") {
            if let mixes, !mixes.isEmpty {
                LazyVStack(spacing: 0) {
                    ForEach(Array(mixes.enumerated()), id: \.element.id) { i, t in
                        MixRow(track: t) { if !app.explainGreyed(t) { player.shuffle = false; player.play(tracks: mixes, at: i, from: "Mixes") } }
                            .modifier(SwipeToRemove(enabled: true, title: "Remove", actionName: "Remove from Mixes") {
                                withAnimation(Theme.ease) { app.facets.removeFromMixes(t) }
                            })
                    }
                }
                .padding(.top, -8)
            } else if mixes != nil {
                Text("Tracks of 30 minutes or more appear here.").font(.subheadline).foregroundStyle(Theme.accessoryDim)
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .task(id: app.library.source) {
            await app.library.loadTracks()
            await app.facets.update(tracks: app.library.tracks)
        }
    }
}

private struct MixRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let track: Track
    let action: () -> Void
    var body: some View {
        let playing = player.current?.track.id == track.id
        let length = length(Int(track.durationInSeconds))
        HStack(spacing: 4) {
            Button(action: action) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 8).frame(width: 64, height: 64)
                        .overlay { if playing { ArtPlayingBars(radius: 8) } }
                    VStack(alignment: .leading, spacing: 1) {
                        Text(track.title).font(.body).lineLimit(2).foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text("\(track.artistLine) · \(length)").font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                    }
                    .multilineTextAlignment(.leading)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityLabel("\(track.title), \(track.artistLine), \(length)")
            Menu { TrackMenuItems(track: track) } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(Theme.accessoryDim)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg).padding(.trailing, -12)
            .accessibilityLabel("More options for \(track.title)")
        }
        .padding(.vertical, 8).frame(minHeight: 80)
        .overlay(alignment: .bottom) { Hairline() }
        .greyed(app.greyed(track: track.id))
    }

    private func length(_ s: Int) -> String {
        let m = (s + 30) / 60
        return m < 60 ? "\(m) min" : "\(m / 60) h \(m % 60) min"
    }
}
