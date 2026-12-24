import SwiftUI

// The user's playlists: the Playlists tab, a playlist page, and the New playlist and Add to playlist sheets.

// MARK: The Playlists tab

struct PlaylistsPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var deleting: PlaylistSummary?
    @DownloadedOnly("playlistsDownloadedOnly") private var downloadedOnly
    @AppStorage(TracksEntry.key) private var tracksEntry = TracksEntry.home

    var body: some View {
        let store = app.playlists
        // Downloaded only: New playlist, then only the downloaded playlists; no library rows or header.
        // Sorted once per list and sort (Playlists.sorted).
        let list = downloadedOnly ? store.sorted(by: app.settings.playlistSort).filter(downloaded) : store.sorted(by: app.settings.playlistSort)
        VStack(alignment: .leading, spacing: 0) {
            Group {
                if !downloadedOnly {
                if tracksEntry == .playlists { tracksRow }
                // Favourites (the heart tile, and what's in it), Recently played, Tracks.
                libraryRow(.playlist, symbol: "heart", title: "Favourites", detail: store.favourites.map { f in
                    [(f.tracks, "track"), (f.albums, "album"), (f.artists, "artist")].filter { $0.0 > 0 }
                        .map { plural(Int($0.0), $0.1) }.joined(separator: " · ")
                }, coral: true)
                // Offline, a row is greyed only when none of its tracks is on the phone. (Favourites'
                // tracks load on its page, so offline it can't tell: it stays as it is.)
                libraryRow(.recentlyPlayed, symbol: "clock", title: "Recently played", detail: nil,
                           greyed: app.reachability.offline && !app.listening.history.songInfo.keys.contains { app.downloads.local($0) != nil })
                if tracksEntry != .playlists { tracksRow }

                Text("Your playlists").font(.title2.weight(.bold)).tracking(-0.3)
                    .padding(.top, 24).padding(.bottom, 6).accessibilityAddTraits(.isHeader)
                }
                Button {
                    // Greyed offline; a tap says why in a banner.
                    if app.reachability.offline {
                        app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can make playlists when you’re back online.")
                    } else { app.nav.newPlaylist = NewPlaylistRequest() }
                } label: {
                    HStack(spacing: 12) {
                        Image(systemName: "plus").font(.system(size: 20, weight: .regular))
                            .frame(width: 48, height: 48)
                            .background(RoundedRectangle(cornerRadius: 10, style: .continuous).fill(PagePill.fill(scheme == .light)))
                        Text("New playlist").font(.body)
                        Spacer()
                    }
                    .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                    .overlay(alignment: .bottom) { if !list.isEmpty { PlaylistsLine.color.frame(height: 0.5) } }
                }
                .buttonStyle(RowStyle())
                .greyed(app.reachability.offline)
            }
            ForEach(list) { p in
                row(p, last: p.id == list.last?.id)
                    // Swipe left any time: a 104pt red Delete with a trash glyph; it asks first.
                    .modifier(SwipeToRemove(enabled: !app.reachability.offline, queue: true, playlist: true, title: "Delete", actionName: "Delete \(p.name)") { deleting = p })
            }
            if downloadedOnly, list.isEmpty, store.list != nil {
                // Nothing downloaded: 76pt under New playlist, the same height on screen as Albums and Artists.
                DownloadedOnlyEmpty(title: "Nothing downloaded yet", action: "Show all playlists", top: 76) { downloadedOnly = false }
            } else if !downloadedOnly, let list = store.list, list.isEmpty {
                Text("Make a playlist here, or with Add to playlist in any track’s ··· menu.")
                    .font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 18)
            } else if store.list == nil, let e = store.error {
                PageError(message: e) { Task { await store.load() } }.padding(.top, 20)
            }
        }
        .task { await store.load() }
        .task { await app.library.loadTracks() }
        .bottomActionSheet(isPresented: Binding(get: { deleting != nil }, set: { if !$0 { deleting = nil } }),
                           message: "Deletes \(deleting?.name ?? "this playlist") on every device. The tracks stay in your library.",
                           action: "Delete playlist") {
            if let p = deleting { Task { await store.delete(p.id) } }
        }
    }

    private var tracksRow: some View {
        let count = app.library.tracks?.count
        return libraryRow(.tracks, symbol: "music-notes", title: "Tracks", detail: count.map { plural($0, "track") },
                          greyed: app.reachability.offline && !app.downloads.items.contains { $0.entries.contains { app.downloads.local($0.track.id) != nil } },
                          shuffle: tracksEntry == .playlists && (count ?? 0) > 0)
    }

    private func libraryRow(_ route: Route, symbol: String, title: String, detail: String?, coral: Bool = false, greyed: Bool = false,
                            shuffle: Bool = false) -> some View {
        let light = scheme == .light
        return Button { app.nav.path.append(route) } label: {
            HStack(spacing: 12) {
                Group {
                    // Tracks uses the outlined two-note glyph (an asset); the rest are SF Symbols.
                    if symbol == "music-notes" { Image("music-notes").resizable().renderingMode(.template).scaledToFit().frame(width: 24, height: 24) }
                    else { Image(systemName: symbol).font(.system(size: 22, weight: .regular)) }
                }
                    .foregroundStyle(coral ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                    .frame(width: 48, height: 48)
                    .background(RoundedRectangle(cornerRadius: 8, style: .continuous)
                        .fill(coral ? AnyShapeStyle(accent.coral.opacity(0.9)) : AnyShapeStyle(PagePill.fill(light))))
                VStack(alignment: .leading, spacing: 1) {
                    Text(title).font(.body)
                    if let detail, !detail.isEmpty {
                        Text(detail).font(.subheadline).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                }
                Spacer(minLength: 8)
                // The Shuffle button takes the chevron's place.
                if shuffle { Color.clear.frame(width: 44, height: 44) } else { Chevron() }
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { PlaylistsLine.color.frame(height: 0.5) }
        }
        .buttonStyle(RowStyle())
        .overlay(alignment: .trailing) {
            if shuffle {
                Button {} label: {   // The design only: the build wires it.
                    Image(systemName: "shuffle").font(.system(size: 17, weight: .medium)).foregroundStyle(Theme.fg)
                        .frame(width: 44, height: 44).background(Circle().fill(PagePill.fill(light)))
                }
                .buttonStyle(IconButtonStyle())
                .accessibilityLabel("Shuffle all tracks")
            }
        }
        .greyed(greyed)
    }

    private func downloaded(_ p: PlaylistSummary) -> Bool {
        app.downloads.item(.playlist, p.id).map { app.downloads.counts($0).complete } ?? false
    }

    private func row(_ p: PlaylistSummary, last: Bool) -> some View {
        Button { app.nav.path.append(Route.userPlaylist(p.id)) } label: {
            HStack(spacing: 12) {
                PlaylistArt(artworks: p.artworks, size: 48, radius: 8)
                VStack(alignment: .leading, spacing: 1) {
                    Text(p.name).font(.body).lineLimit(1)
                    // Offline, a downloaded playlist shows ↓; the rest say so and dim.
                    HStack(spacing: 4) {
                        if app.reachability.offline, downloaded(p) { Image(systemName: "arrow.down.to.line").font(.system(size: 11, weight: .semibold)) }
                        Text((p.trackCount == 0 ? "No tracks yet" : plural(Int(p.trackCount), "track")) + (app.reachability.offline && !downloaded(p) ? " · Not downloaded" : ""))
                    }
                    .font(.subheadline).foregroundStyle(accent.secondary)
                }
                Spacer(minLength: 8)
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { if !last { PlaylistsLine.color.frame(height: 0.5) } }
        }
        .buttonStyle(RowStyle())
        .opacity(app.reachability.offline && !downloaded(p) ? 0.4 : 1)
        .accessibilityLabel("\(p.name), \(plural(Int(p.trackCount), "track"))\(app.reachability.offline && !downloaded(p) ? ", not downloaded" : "")")
    }
}

/// The Playlists tab's bar button: sort.
struct PlaylistsControls: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var sorting = false
    @DownloadedOnly("playlistsDownloadedOnly") private var downloadedOnly

    var body: some View {
        @Bindable var settings = app.settings
        // The sort glyph only; no Edit mode.
        SortButton(label: "Sort: \(["name": "name", "added": "recently added"][app.settings.playlistSort] ?? "recently changed")", filtered: downloadedOnly) { sorting = true }
            .accessibilityIdentifier("sort-playlists")
            .sortMenu("Sort by", isPresented: $sorting, selection: $settings.playlistSort,
                      options: [("recent", "Recently changed"), ("added", "Recently added"), ("name", "Name")], trailing: true,
                      downloadedOnly: $downloadedOnly)
    }
}

/// A playlist's cover: the mosaic of its first four albums, or a note on an empty playlist.
struct PlaylistArt: View {
    @Environment(\.colorScheme) private var scheme
    @Environment(Accent.self) private var accent
    let artworks: [Artwork]
    var size: CGFloat? = nil
    var radius: CGFloat = 0
    var body: some View {
        Group {
            if artworks.isEmpty {
                // Outlined notes in translucent white on a dark accent field.
                Image("music-notes").resizable().renderingMode(.template).scaledToFit()
                    .frame(width: size.map { $0 * 0.25 } ?? 96, height: size.map { $0 * 0.25 } ?? 96)
                    .foregroundStyle(.white.opacity(0.5))
                    .frame(maxWidth: .infinity, maxHeight: .infinity)
                    .background(LinearGradient(colors: [accent.hsl(0.40, 0.30), accent.hsl(0.30, 0.16)], startPoint: .topLeading, endPoint: .bottomTrailing))
            } else {
                Mosaic(artworks: artworks, size: (size ?? 240) < 100 ? .small : .medium)
            }
        }
        .frame(width: size, height: size)
        .clipShape(RoundedRectangle(cornerRadius: radius, style: .continuous))
        .overlay { if radius > 0, !artworks.isEmpty { RoundedRectangle(cornerRadius: radius, style: .continuous).strokeBorder(CoverEdge.color, lineWidth: 0.5) } }
    }
}
