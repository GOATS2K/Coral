import SwiftUI

// The user's playlists: the Playlists tab, a playlist page, and the New playlist and Add to playlist sheets.

/// "New playlist", optionally starting with a track (from Add to playlist).
struct NewPlaylistRequest: Identifiable {
    let id = UUID()
    var seed: Track?
}

// MARK: The Playlists tab

struct PlaylistsPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @State private var deleting: PlaylistSummary?
    @DownloadedOnly("playlistsDownloadedOnly") private var downloadedOnly

    var body: some View {
        let store = app.playlists
        // Downloaded only: New playlist, then only the downloaded playlists; no library rows or header.
        let list = sorted((store.list ?? []).filter { !downloadedOnly || downloaded($0) })
        VStack(alignment: .leading, spacing: 0) {
            Group {
                if !downloadedOnly {
                // Favourites (the heart tile, and what's in it), Recently played, Tracks.
                libraryRow(.playlist, symbol: "heart", title: "Favourites", detail: store.favourites.map { f in
                    [(f.tracks, "track"), (f.albums, "album"), (f.artists, "artist")].filter { $0.0 > 0 }
                        .map { plural(Int($0.0), $0.1) }.joined(separator: " · ")
                }, coral: true)
                // Offline, a row is greyed only when none of its tracks is on the phone. (Favourites'
                // tracks load on its page, so offline it can't tell: it stays as it is.)
                libraryRow(.recentlyPlayed, symbol: "clock", title: "Recently played", detail: nil,
                           greyed: app.offline && !app.history.songInfo.keys.contains { app.downloads.local($0) != nil })
                libraryRow(.tracks, symbol: "music-notes", title: "Tracks", detail: app.library.tracks.map { plural($0.count, "track") },
                           greyed: app.offline && !app.downloads.items.contains { $0.entries.contains { app.downloads.local($0.track.id) != nil } })

                Text("Your playlists").font(.title2.weight(.bold)).tracking(-0.3)
                    .padding(.top, 24).padding(.bottom, 6).accessibilityAddTraits(.isHeader)
                }
                Button {
                    // Greyed offline; a tap says why in a banner.
                    if app.offline {
                        app.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can make playlists when you’re back online.")
                    } else { app.newPlaylist = NewPlaylistRequest() }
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
                .greyed(app.offline)
            }
            ForEach(list) { p in
                row(p, last: p.id == list.last?.id)
                    // Swipe left any time: a 104pt red Delete with a trash glyph; it asks first.
                    .modifier(SwipeToRemove(enabled: !app.offline, queue: true, playlist: true, title: "Delete", actionName: "Delete \(p.name)") { deleting = p })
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

    private func libraryRow(_ route: Route, symbol: String, title: String, detail: String?, coral: Bool = false, greyed: Bool = false) -> some View {
        let light = scheme == .light
        return Button { app.path.append(route) } label: {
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
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { PlaylistsLine.color.frame(height: 0.5) }
        }
        .buttonStyle(RowStyle())
        .greyed(greyed)
    }

    private func downloaded(_ p: PlaylistSummary) -> Bool {
        app.downloads.item(.playlist, p.id).map { app.downloads.counts($0).complete } ?? false
    }

    private func sorted(_ list: [PlaylistSummary]) -> [PlaylistSummary] {
        // Recently changed (the default), Recently added, Name.
        switch app.playlistSort {
        case "name": list.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        case "added": list.sorted { $0.createdAt > $1.createdAt }
        default: list.sorted { $0.updatedAt > $1.updatedAt }
        }
    }

    private func row(_ p: PlaylistSummary, last: Bool) -> some View {
        Button { app.path.append(Route.userPlaylist(p.id)) } label: {
            HStack(spacing: 12) {
                PlaylistArt(artworks: p.artworks, size: 48, radius: 8)
                VStack(alignment: .leading, spacing: 1) {
                    Text(p.name).font(.body).lineLimit(1)
                    // Offline, a downloaded playlist shows ↓; the rest say so and dim.
                    HStack(spacing: 4) {
                        if app.offline, downloaded(p) { Image(systemName: "arrow.down.to.line").font(.system(size: 11, weight: .semibold)) }
                        Text((p.trackCount == 0 ? "No tracks yet" : plural(Int(p.trackCount), "track")) + (app.offline && !downloaded(p) ? " · Not downloaded" : ""))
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
        .opacity(app.offline && !downloaded(p) ? 0.4 : 1)
        .accessibilityLabel("\(p.name), \(plural(Int(p.trackCount), "track"))\(app.offline && !downloaded(p) ? ", not downloaded" : "")")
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
        @Bindable var app = app
        // The sort glyph only; no Edit mode.
        SortButton(label: "Sort: \(["name": "name", "added": "recently added"][app.playlistSort] ?? "recently changed")", filtered: downloadedOnly) { sorting = true }
            .accessibilityIdentifier("sort-playlists")
            .sortMenu("Sort by", isPresented: $sorting, selection: $app.playlistSort,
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

// MARK: A playlist

struct UserPlaylistView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let id: String
    /// The offset is observed only by the views that follow it; `scrolled` changes once per crossing.
    @State private var pageScroll = SheetScroll()
    @State private var scrolled = false
    @State private var editing = false
    @State private var name = ""
    @State private var recs: [Track]?
    @State private var added: Set<String> = []
    @State private var deleting = false
    @State private var addingMusic = false
    @State private var reload = 0

    var body: some View {
        // Task 105: the playlist as last opened, or built from its download, until the server answers.
        let p = app.playlists.local(id)
        GeometryReader { geo in
            let w = geo.size.width
            let top = geo.safeAreaInsets.top
            ZStack(alignment: .top) {
                OffsetReader(scroll: pageScroll) { y in Wash(colors: accent.colors, glow: accent.glow, height: geo.size.height + top + geo.safeAreaInsets.bottom, glowY: max(-120, 330 - y), page: true) }
                    .ignoresSafeArea()
                PlaylistArt(artworks: p?.artworks ?? [])
                    .frame(width: w, height: w).clipped()
                    .overlay(alignment: .top) { ArtScrim() }
                    .overlay(OffsetReader(scroll: pageScroll) { y in ArtCover(progress: max(0, y / w)) })
                    .ignoresSafeArea(edges: .top)
                    .accessibilityHidden(true)
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: w - top)
                        panel(p)
                            .frame(maxWidth: .infinity, minHeight: geo.size.height, alignment: .top)
                            .background(alignment: .top) { PanelGlass().padding(.bottom, -1200) }
                    }
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, v in
                    pageScroll.y = v
                    let s = v > w - top - 52
                    if s != scrolled { scrolled = s }
                }
                if scrolled {
                    PageBar(back: app.backTitle(.userPlaylist(id), in: section), title: p?.name, frosted: true) { bar(p, overArt: false) }
                        .transition(.opacity)
                } else {
                    HStack(spacing: 8) {
                        Button { app.path.removeLast() } label: { OverArtIcon(symbol: "chevron.left") }
                            .buttonStyle(IconButtonStyle()).accessibilityLabel("Back")
                        Spacer()
                        bar(p, overArt: true)
                    }
                    .padding(.horizontal, 16).frame(height: 44)
                }
            }
            .animation(.easeOut(duration: 0.18), value: scrolled)
            .modifier(HeroStatusBar(overArt: !scrolled))
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        .bottomActionSheet(isPresented: $deleting, message: "Deletes \(p?.name ?? "this playlist") on every device. The tracks stay in your library.",
                           action: "Delete playlist") {
            Task { await app.playlists.delete(id); if app.path.last == .userPlaylist(id) { app.path.removeLast() } }
        }
        .sheet(isPresented: $addingMusic) { AddMusicSheet(playlistId: id, name: p?.name ?? "playlist") }
        .onAppear { if let p = app.playlists.local(id) { lighting?.lightPage(app.api?.url(p.artworks.first?.medium), in: section) } }
        // A failed open tries again when the network comes back, or when the app is back online.
        .onChange(of: app.networkReturned) { if app.playlists.openFailed.contains(id), !app.offline { reload += 1 } }
        .task(id: "\(reload) \(app.offline)") {
            let p = await app.playlists.open(id)
            if !editing { name = p?.name ?? "" }
            lighting?.lightPage(app.api?.url(p?.artworks.first?.medium), in: section)
            if !app.offline, recs == nil { recs = await app.playlists.recommendations(id) }
            #if DEBUG
            RatingDesign.ratePlaylistRecs(recs ?? [], playlist: id, app: app)
            #endif
        }
    }

    /// The top bar: Add music (+) and ···, or Done while editing.
    @ViewBuilder private func bar(_ p: Playlist?, overArt: Bool) -> some View {
        if editing {
            Button { finishEditing() } label: {
                Text("Done").font(.headline).foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
                    .padding(.horizontal, 18).padding(.vertical, 4).frame(minHeight: 36).background(Capsule().fill(accent.coral))
            }
            .buttonStyle(PressStyle())
        } else {
            // An empty playlist has only ···: its Add music button is on the page.
            // Adding needs the server, so there's no + offline.
            if p?.tracks.isEmpty == false, !app.offline {
                Button { addMusic() } label: {
                    if overArt { OverArtIcon(symbol: "plus") } else { Image(systemName: "plus").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44) }
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Add music")
            }
            Menu {
                // Offline, Edit is hidden (it needs the server).
                if entriesEditable { Button { name = p?.name ?? ""; editing = true } label: { Label("Edit", systemImage: "pencil") } }
                if let p, !p.tracks.isEmpty {
                    Button { for t in p.orderedTracks { player.enqueue(t) } } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }
                }
                Button(role: .destructive) { deleting = true } label: { Label("Delete playlist", systemImage: "trash") }
            } label: {
                if overArt { OverArtIcon(symbol: "ellipsis") } else { Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44) }
            }
            .tint(Theme.fg).accessibilityLabel("More options")
        }
    }

    private func panel(_ p: Playlist?) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            if let p {
                if editing {
                    // Edit: the title becomes a field with a pencil.
                    HStack {
                        TextField("Playlist name", text: $name).font(.title2.weight(.semibold)).submitLabel(.done)
                            .onSubmit { finishEditing() }
                        Image(systemName: "pencil").font(.system(size: 15)).foregroundStyle(accent.secondary)
                    }
                    .padding(.horizontal, 12).padding(.vertical, 6).frame(minHeight: 48)
                    .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(PagePill.fill(scheme == .light)))
                } else {
                    Text(p.name).font(.title.weight(.bold)).tracking(-0.52)
                        .fixedSize(horizontal: false, vertical: true).accessibilityAddTraits(.isHeader)
                }
                Text(meta(p)).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary).padding(.top, editing ? 8 : 2)
                    .accessibilityLabel(meta(p, spoken: true))
                if p.tracks.isEmpty || editing {
                    Button { addMusic() } label: {
                        HStack(spacing: 8) { Image(systemName: "plus").font(.system(size: 15, weight: .semibold)); Text("Add music") }
                            .foregroundStyle(p.tracks.isEmpty ? (scheme == .light ? Color.white : Theme.onCoral) : Theme.fg)
                            .modifier(PagePill())
                            .background(Capsule().fill(p.tracks.isEmpty ? accent.coral : PagePill.fill(scheme == .light)))
                    }
                    .buttonStyle(PressStyle()).padding(.top, 16)
                    if p.tracks.isEmpty {
                        Text("Or use Add to playlist in any track’s ··· menu.")
                            .font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 16)
                    }
                } else {
                    HStack {
                        // Offline with nothing of it on the phone: nothing to play until the server is back.
                        let nothingHere = app.offline && !p.tracks.contains { app.downloads.local($0.track.id) != nil }
                        PlayShuffle(name: p.name, context: .playlist(p.id), play: { start(p) }, shuffle: { start(p, shuffled: true) })
                            .disabled(nothingHere).opacity(nothingHere ? 0.4 : 1)
                        Spacer(minLength: 8)
                        DownloadCircle(name: p.name, item: app.downloads.item(.playlist, p.id)) {
                            app.downloads.download(playlist: p, quality: app.downloadQuality.query ?? "original")
                        }
                    }
                    .padding(.top, 16)
                }
                // The server didn't answer; what's saved stays under the notice.
                if loadFailed, !editing { LoadFailedNotice { reload += 1 }.padding(.top, 20) }
                if !p.tracks.isEmpty {
                    if editing { editList(p).padding(.top, 16) } else { trackList(p).padding(.top, 16) }
                    if !editing {
                        Text(countAndLength(p))
                            .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary).padding(.top, 12)
                            .accessibilityLabel(countAndLength(p, spoken: true))
                        // More like this is the server's: hidden offline.
                        if !app.offline { recsSection(p).padding(.top, 32) }
                    }
                }
            } else if app.offline {
                // Offline, never opened here and not downloaded.
                NotDownloaded(noun: "playlist") { reload += 1 }.padding(.top, 20)
            } else if app.playlists.openFailed.contains(id), let e = app.playlists.error {
                PageError(message: e) { reload += 1 }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        // An empty playlist's panel keeps the 16pt margin even when its content is narrow.
        .frame(maxWidth: .infinity, alignment: .leading)
        .padding(.horizontal, 16).padding(.top, 22).padding(.bottom, 32)
    }

    private func meta(_ p: Playlist, spoken: Bool = false) -> String {
        if p.tracks.isEmpty { return "Playlist · no tracks yet" }
        // Offline: "Playlist · 3 of 15 tracks downloaded", as on an album.
        if app.offline {
            let have = Set(p.tracks.map(\.track.id)).filter { app.downloads.local($0) != nil }.count
            return "Playlist · \(have) of \(plural(p.tracks.count, "track")) downloaded"
        }
        return "Playlist · \(countAndLength(p, spoken: spoken))"
    }

    /// Online, the server didn't answer (in time), and the page shows what's saved.
    private var loadFailed: Bool { !app.offline && app.playlists.openFailed.contains(id) }

    /// Removing and reordering name the server's entries: only on a playlist the server has sent (not one built
    /// from its download, whose entries have no server ids), and not offline.
    private var entriesEditable: Bool { !app.offline && app.playlists.details[id] != nil }

    /// "3 tracks · 12 min", or just "3 tracks" when there is nothing to time (never "0 sec").
    private func countAndLength(_ p: Playlist, spoken: Bool = false) -> String {
        let s = Int(p.durationInSeconds), count = plural(p.tracks.count, "track")
        return s > 0 ? "\(count)\(spoken ? "," : " ·") \(durationText(s, spoken: spoken))" : count
    }

    private func trackList(_ p: Playlist) -> some View {
        let entries = p.tracks.sorted { $0.position < $1.position }
        return VStack(spacing: 0) {
            ForEach(Array(entries.enumerated()), id: \.element.id) { i, e in
                PlaylistTrackRow(entry: e, marked: loadFailed, removable: entriesEditable) {
                    // A greyed row says why it doesn't play.
                    if !app.explainGreyed(e.track) { start(p, at: i) }
                } remove: { Task { await app.playlists.remove(e, from: id) } }
                    .modifier(SwipeToRemove(enabled: entriesEditable, title: "Remove", actionName: "Remove from playlist") {
                        Task { await app.playlists.remove(e, from: id) }
                    })
            }
        }
    }

    /// Edit: drag handles to reorder; swipe still removes.
    private func editList(_ p: Playlist) -> some View {
        let entries = p.tracks.sorted { $0.position < $1.position }
        return List {
            ForEach(entries, id: \.id) { e in
                HStack(spacing: 12) {
                    Cover(url: app.api?.url((e.artworks ?? app.artwork(e.track.album.id))?.small), radius: 6).frame(width: 40, height: 40)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(e.track.title).font(.callout).lineLimit(1)
                        Text(e.track.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                    Spacer()
                }
                .listRowBackground(Color.clear)
                .listRowInsets(EdgeInsets())
                .listRowSeparatorTint(Theme.line)
                .padding(.vertical, 6).frame(minHeight: 56)
            }
            .onMove { from, to in
                guard let f = from.first else { return }
                let target = to > f ? to - 1 : to
                Task { await app.playlists.move(entries[f], in: id, to: target) }
            }
            // No red ⊖ circles (the user's rule): handles reorder; swipe removes outside Edit.
        }
        .listStyle(.plain)
        .scrollContentBackground(.hidden)
        .scrollDisabled(true)
        .environment(\.editMode, .constant(.active))
        .frame(height: CGFloat(entries.count) * 57)
    }

    /// More like this, each with a + that adds it here (a check once added); refresh asks again.
    private func recsSection(_ p: Playlist) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            HStack {
                Text("More like this").font(.title2.weight(.bold)).tracking(-0.3).accessibilityAddTraits(.isHeader)
                Spacer()
                Button { recs = nil; Task { recs = await app.playlists.recommendations(id) } } label: {
                    Image(systemName: "arrow.clockwise").font(.system(size: 15, weight: .semibold)).foregroundStyle(Theme.fg)
                        .frame(width: 36, height: 36).background(Circle().fill(PagePill.fill(scheme == .light)))
                        .frame(width: 44, height: 44)
                }
                .buttonStyle(IconButtonStyle()).padding(.trailing, -4).accessibilityLabel("New recommendations")
            }
            if let recs {
                if recs.isEmpty {
                    Text("Coral hasn’t analysed these tracks yet.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 8)
                }
                ForEach(recs) { t in
                    let done = added.contains(t.id)
                    HStack(spacing: 12) {
                        Button { player.play(tracks: [t], from: p.name) } label: {
                            HStack(spacing: 12) {
                                Cover(url: app.api?.url(app.artwork(t.album.id)?.small), radius: 6).frame(width: 40, height: 40)
                                VStack(alignment: .leading, spacing: 0) {
                                    Text(t.title).font(.callout).lineLimit(1)
                                    Text(t.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                                }
                                .frame(maxWidth: .infinity, alignment: .leading)
                            }
                            .contentShape(Rectangle())
                        }
                        .buttonStyle(RowStyle())
                        .accessibilityLabel("\(t.title), \(t.artistLine)\(RatedMark.spoken(app.ratings.rating(t.id, .playlist(id))))")
                        RatedMark(trackId: t.id, context: .playlist(id))
                        // The track menu, with Like and Dislike for this playlist (task 324).
                        Menu {
                            TrackMenuItems(track: t, rate: .playlist(id))
                        } label: {
                            Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(accent.secondary)
                                .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
                        }
                        .tint(Theme.fg)
                        .padding(.horizontal, -6)
                        .accessibilityLabel("More options for \(t.title)")
                        Button {
                            guard !done else { return }
                            added.insert(t.id)
                            Task { await app.playlists.add([t], to: id) }
                        } label: {
                            Image(systemName: done ? "checkmark" : "plus").font(.system(size: 14, weight: .semibold))
                                .foregroundStyle(done ? (scheme == .light ? Color.white : Theme.onCoral) : Theme.fg)
                                .frame(width: 30, height: 30)
                                .background(Circle().fill(done ? accent.coral : PagePill.fill(scheme == .light)))
                                .frame(width: 44, height: 44)
                        }
                        .buttonStyle(IconButtonStyle()).padding(.trailing, -7)
                        .accessibilityLabel(done ? "\(t.title) added" : "Add \(t.title) to this playlist")
                    }
                    .padding(.vertical, 6).frame(minHeight: 56)
                    .overlay(alignment: .bottom) { Theme.line.frame(height: 1).padding(.leading, 52) }
                }
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 20)
            }
        }
    }

    private func finishEditing() {
        let n = name.trimmingCharacters(in: .whitespaces)
        editing = false
        if !n.isEmpty, n != app.playlists.details[id]?.name { Task { await app.playlists.rename(id, to: n) } }
    }

    /// Add music: search, where every track's ··· has Add to playlist.
    private func addMusic() { addingMusic = true }

    private func start(_ p: Playlist, at i: Int = 0, shuffled: Bool = false) {
        let tracks = p.orderedTracks
        guard !tracks.isEmpty else { return }
        // Offline, Play and Shuffle start on a track that's on the phone (as AlbumView).
        let pool = tracks.indices.filter { !app.greyed(track: tracks[$0].id) }
        let first = app.greyed(track: tracks[i].id) ? (pool.first ?? i) : i
        player.shuffle = shuffled
        player.play(tracks: tracks, at: shuffled ? (pool.randomElement() ?? 0) : first, from: p.name, playlist: p.id, context: .playlist(p.id))
    }
}

/// A playlist row: 40pt art, title, artist, duration and ···, which adds "Remove from this playlist".
private struct PlaylistTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let entry: PlaylistTrack
    /// After a failed load, downloaded rows carry the ↓ mark (offline they always do).
    var marked = false
    /// Remove from playlist is offered (see UserPlaylistView.entriesEditable).
    var removable = true
    let action: () -> Void
    let remove: () -> Void

    var body: some View {
        let t = entry.track
        let playing = player.current?.track.id == t.id
        HStack(spacing: 4) {
            Button(action: action) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url((entry.artworks ?? app.artwork(t.album.id))?.small), radius: 6).frame(width: 40, height: 40)
                        .overlay { if playing { ArtPlayingBars(radius: 6) } }
                    VStack(alignment: .leading, spacing: 0) {
                        Text(t.title).font(.callout.weight(playing ? .semibold : .regular)).lineLimit(1)
                            .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text(t.artistLine).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    TrackDownloadMark(trackId: t.id, item: nil, always: marked)
                    Text(fmt(Double(t.durationInSeconds))).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityAddTraits(playing ? .isSelected : [])
            Menu {
                TrackMenuItems(track: t)
                // Remove from playlist in its own group after Don't recommend.
                if removable { Divider(); Button(role: .destructive, action: remove) { Label("Remove from playlist", systemImage: "trash") } }
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -10)
            .accessibilityLabel("More options for \(t.title)")
        }
        .padding(.vertical, 6).frame(minHeight: 56)
        .background(Theme.ground.opacity(0.001))
        // Offline, tracks that aren't on the phone are greyed, as on an album.
        .greyed(app.greyed(track: t.id))
        .overlay(alignment: .bottom) { Theme.line.frame(height: 1).padding(.leading, 52) }
    }
}

// MARK: Sheets

/// Cancel, New playlist, Create; the cover, the name field and what it starts with.
struct NewPlaylistSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let seed: Track?
    @State private var name = ""
    @State private var saving = false
    @FocusState private var focused: Bool

    var body: some View {
        let ok = !name.trimmingCharacters(in: .whitespaces).isEmpty && !saving
        VStack(spacing: 0) {
            HStack {
                Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg)
                Spacer()
                Button("Create") { create() }.font(.headline).foregroundStyle(ok ? SheetInk2.create : NewPlaylistInk.disabled).disabled(!ok)
            }
            .overlay { SheetTitle(text: "New playlist") }
            .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            Group {
                if let seed {
                    Cover(url: app.api?.url(app.artwork(seed.album.id)?.medium), radius: 16)
                } else {
                    // A glass tile with a note: the field's fill and edge; the glyph #B8C1CC / #4F5A67.
                    Image("music-notes").resizable().renderingMode(.template).scaledToFit().frame(width: 48, height: 48)
                        .foregroundStyle(SheetInk2.secondary)
                        .frame(maxWidth: .infinity, maxHeight: .infinity)
                        .background(RoundedRectangle(cornerRadius: 16, style: .continuous).fill(SheetField.fill))
                        .overlay(RoundedRectangle(cornerRadius: 16, style: .continuous).strokeBorder(SheetField.edge, lineWidth: 1))
                }
            }
            .frame(width: 148, height: 148).padding(.top, 20)
            // The placeholder in the field's font, #9AA3AE dark / #4F5A67 light.
            TextField("", text: $name, prompt: Text("Playlist name").foregroundStyle(NewPlaylistInk.placeholder))
                .font(.title3.weight(.semibold)).multilineTextAlignment(.center)
                .accessibilityIdentifier("Playlist name")
                .focused($focused).submitLabel(.done).onSubmit { if ok { create() } }
                .tint(SheetField.caret)
                .padding(.horizontal, 16).padding(.vertical, 6).frame(minHeight: 52)
                // White 8% / ink 5.6%, so the placeholder keeps 5:1.
                .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(SheetField.fill))
                .overlay(RoundedRectangle(cornerRadius: 14, style: .continuous).strokeBorder(SheetField.edge, lineWidth: 1))
                .padding(.horizontal, 16).padding(.top, 20)
            if let seed {
                Text("Starts with \(seed.title)").font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1).padding(.top, 10).padding(.horizontal, 16)
            }
            Spacer()
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear { focused = true }
    }

    private func create() {
        let n = name.trimmingCharacters(in: .whitespaces)
        saving = true
        Task {
            let p = await app.playlists.create(name: n, tracks: seed.map { [$0] } ?? [])
            saving = false
            guard let p else { return }
            dismiss()
            // Made from the Playlists tab: open it, ready for music.
            if seed == nil { app.path.append(.userPlaylist(p.id)) }
        }
    }
}

/// The track, New playlist, then every playlist ("Already in it" with a check when it is).
struct AddToPlaylistSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let track: Track

    var body: some View {
        let store = app.playlists
        VStack(spacing: 0) {
            HStack { Button("Cancel") { dismiss() }.font(.body).foregroundStyle(Theme.fg); Spacer() }
                .overlay { SheetTitle(text: "Add to playlist") }
                .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            ScrollView {
                VStack(spacing: 0) {
                    HStack(spacing: 12) {
                        Cover(url: app.api?.url(app.artwork(track.album.id)?.small), radius: 6).frame(width: 40, height: 40)
                        VStack(alignment: .leading, spacing: 0) {
                            Text(track.title).font(.callout).lineLimit(1)
                            Text(track.artistLine).font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1)
                        }
                        Spacer()
                    }
                    .padding(.vertical, 10).padding(.horizontal, 12)
                    .background(RoundedRectangle(cornerRadius: 14, style: .continuous).fill(Theme.fg.opacity(0.06)))
                    .padding(.top, 8).padding(.bottom, 12)
                    Button {
                        dismiss()
                        let t = track
                        Task { try? await Task.sleep(for: .milliseconds(400)); app.newPlaylist = NewPlaylistRequest(seed: t) }
                    } label: {
                        HStack(spacing: 14) {
                            Image(systemName: "plus").font(.system(size: 22)).foregroundStyle(scheme == .light ? Color.white : Theme.onCoral)
                                .frame(width: 48, height: 48).background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(accent.coral))
                            Text("New playlist").font(.body)
                            Spacer()
                        }
                        .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                    }
                    .buttonStyle(RowStyle())
                    ForEach(store.list ?? []) { p in
                        let has = store.contains(p.id, track)
                        Button {
                            dismiss()
                            let notice = QueueNotice(artwork: app.artwork(track.album.id), text: "Added to \(p.name)",
                                                     undoPlaylist: PlaylistAdd(playlistId: p.id, trackId: track.id))
                            Task {
                                await store.add([track], to: p.id)
                                // Undo appears once the add has landed, so it has an entry to take out.
                                app.queueNotice = notice
                            }
                        } label: {
                            HStack(spacing: 14) {
                                PlaylistArt(artworks: p.artworks, size: 48, radius: 8)
                                VStack(alignment: .leading, spacing: 1) {
                                    Text(p.name).font(.body).lineLimit(1)
                                    Text(has ? "Already in it" : plural(Int(p.trackCount), "track")).font(.subheadline).foregroundStyle(SheetInk2.secondary)
                                }
                                Spacer()
                                if has { Image(systemName: "checkmark").font(.callout.weight(.semibold)).foregroundStyle(SheetInk2.secondary) }
                            }
                            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
                            .overlay(alignment: .bottom) { Theme.fg.opacity(0.14).frame(height: 0.5) }
                        }
                        .buttonStyle(RowStyle())
                        .disabled(has)
                        .accessibilityLabel(has ? "\(p.name), already in it" : "Add to \(p.name)")
                    }
                }
                .padding(.horizontal, 16).padding(.top, 12)
            }
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .task {
            await store.load()
            // Which playlists already have it.
            await withTaskGroup(of: Void.self) { g in
                for p in store.list ?? [] where store.details[p.id] == nil { g.addTask { await store.open(p.id) } }
            }
        }
    }
}

/// Sheet text on SheetColor.card (New playlist, Add to playlist), dark and light.
enum SheetInk2 {
    static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let secondary = dyn(UIColor(hex: 0x4F5A67), UIColor(hex: 0xB8C1CC))
    static let create = dyn(UIColor(hex: 0x7C403C), UIColor(hex: 0xFF8A7E))
}

// MARK: Add music

/// "Add to <playlist>": search the library, + on each track (a tick once added), Done.
struct AddMusicSheet: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dismiss) private var dismiss
    @Environment(\.colorScheme) private var scheme
    let playlistId: String
    let name: String
    @State private var query = ""
    @State private var results: [Track] = []
    @State private var added: Set<String> = []
    @FocusState private var focused: Bool

    var body: some View {
        VStack(spacing: 0) {
            HStack { Spacer(); Button("Done") { dismiss() }.font(.headline).foregroundStyle(SheetInk2.create) }
                .overlay { SheetTitle(text: "Add to \(name)") }
                .frame(height: 44).padding(.horizontal, 16).padding(.top, 12)
            HStack(spacing: 8) {
                Image(systemName: "magnifyingglass").font(.system(size: 16)).foregroundStyle(SheetInk2.secondary)
                TextField("", text: $query, prompt: Text("Artists, albums, tracks").foregroundStyle(SheetInk2.secondary))
                    .font(.body).focused($focused).autocorrectionDisabled().submitLabel(.search).tint(accent.coral)
                if !query.isEmpty {
                    Button { query = "" } label: { Image(systemName: "xmark.circle.fill").foregroundStyle(SheetInk2.secondary) }
                        .accessibilityLabel("Clear")
                }
            }
            .padding(.horizontal, 12).padding(.vertical, 4).frame(minHeight: 40)
            .background(RoundedRectangle(cornerRadius: 12, style: .continuous).fill(Theme.fg.opacity(0.08)))
            .padding(.horizontal, 16).padding(.top, 8)
            ScrollView {
                LazyVStack(spacing: 0) {
                    ForEach(results) { t in row(t) }
                }
                .padding(.horizontal, 16).padding(.top, 8)
            }
            .scrollDismissesKeyboard(.immediately)
        }
        .presentationDetents([.large])
        .presentationBackground(SheetColor.card)
        .presentationDragIndicator(.visible)
        .onAppear {
            focused = true
            added = Set(app.playlists.details[playlistId]?.tracks.map(\.track.id) ?? [])
        }
        .task(id: query) {
            let q = query.trimmingCharacters(in: .whitespaces)
            guard !q.isEmpty else { results = []; return }
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled, let api = app.api else { return }
            let res = try? await api.run { try await $0.search(query: .init(query: q, limit: 40, _type: .tracks)).ok.body.json }
            if !Task.isCancelled { results = (res?.data.tracks ?? []).map(Track.init) }
        }
    }

    private func row(_ t: Track) -> some View {
        let on = added.contains(t.id)
        let light = scheme == .light
        return HStack(spacing: 12) {
            Cover(url: app.api?.url(app.artwork(t.album.id)?.small), radius: 6).frame(width: 40, height: 40)
            VStack(alignment: .leading, spacing: 0) {
                // 16/13.
                Text(t.title).font(.callout).lineLimit(1)
                Text(t.artistLine).font(.footnote).foregroundStyle(SheetInk2.secondary).lineLimit(1)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            Button {
                guard !on else { return }
                added.insert(t.id)
                Task { await app.playlists.add([t], to: playlistId) }
            } label: {
                Image(systemName: on ? "checkmark" : "plus").font(.system(size: 15, weight: .semibold))
                    .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                    .frame(width: 32, height: 32)
                    .background(Circle().fill(on ? AnyShapeStyle(accent.coral) : AnyShapeStyle(PagePill.fill(light))))
                    .overlay(Circle().strokeBorder(PagePill.sheen(light, hidden: on), lineWidth: 1))
                    .frame(width: 44, height: 44).contentShape(Rectangle())
            }
            .buttonStyle(PressStyle())
            .padding(.trailing, -6)
            .accessibilityLabel(on ? "\(t.title), added" : "Add \(t.title)")
        }
        .padding(.vertical, 6).frame(minHeight: 56)
        .overlay(alignment: .bottom) { Theme.fg.opacity(0.14).frame(height: 0.5) }
    }
}

/// A sheet's centred title between Cancel and Done/Create: it keeps clear of them as the text grows (Larger Text).
struct SheetTitle: View {
    let text: String
    @ScaledMetric(relativeTo: .body) private var side: CGFloat = 72
    var body: some View {
        Text(text).font(.headline).lineLimit(1).minimumScaleFactor(0.7)
            .padding(.horizontal, side).accessibilityAddTraits(.isHeader)
    }
}

/// New playlist's placeholder and disabled colours, dark and light.
enum NewPlaylistInk {
    private static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let placeholder = dyn(UIColor(hex: 0x4F5A67), UIColor(hex: 0x9AA3AE))
    static let disabled = dyn(UIColor(hex: 0x111821, alpha: 0.28), UIColor(hex: 0xEEF2F6, alpha: 0.3))
}

/// The text field on New playlist and Add folder.
enum SheetField {
    private static func dyn(_ light: UIColor, _ dark: UIColor) -> Color { Color(UIColor { $0.userInterfaceStyle == .light ? light : dark }) }
    static let fill = dyn(UIColor(hex: 0x111821, alpha: 0.056), UIColor(white: 1, alpha: 0.08))
    static let edge = dyn(UIColor(hex: 0x111821, alpha: 0.098), UIColor(white: 1, alpha: 0.14))
    static let caret = dyn(UIColor(hex: 0x7C403C), UIColor(hex: 0xFF6B5E))
}

/// 0.5pt hairlines across the content width.
enum PlaylistsLine {
    static let color = Color(UIColor { $0.userInterfaceStyle == .light ? UIColor(hex: 0x111821, alpha: 0.112) : UIColor(white: 1, alpha: 0.16) })
}
