import SwiftUI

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
                OffsetReader(scroll: pageScroll) { y in Wash(glow: accent.glow, height: geo.size.height + top + geo.safeAreaInsets.bottom, glowY: max(-120, 330 - y), page: true) }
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
                        Button { app.nav.path.removeLast() } label: { OverArtIcon(symbol: "chevron.left") }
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
            Task { await app.playlists.delete(id); if app.nav.path.last == .userPlaylist(id) { app.nav.path.removeLast() } }
        }
        .sheet(isPresented: $addingMusic) { AddMusicSheet(playlistId: id, name: p?.name ?? "playlist") }
        .onAppear { if let p = app.playlists.local(id) { lighting?.lightPage(app.api?.url(p.artworks.first?.medium), in: section) } }
        // A failed open tries again when the network comes back, or when the app is back online.
        .onChange(of: app.reachability.networkReturned) { if app.playlists.openFailed.contains(id), !app.reachability.offline { reload += 1 } }
        .task(id: "\(reload) \(app.reachability.offline)") {
            let p = await app.playlists.open(id)
            if !editing { name = p?.name ?? "" }
            lighting?.lightPage(app.api?.url(p?.artworks.first?.medium), in: section)
            if !app.reachability.offline, recs == nil { recs = await app.playlists.recommendations(id) }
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
            if p?.tracks.isEmpty == false, !app.reachability.offline {
                Button { addMusic() } label: {
                    if overArt { OverArtIcon(symbol: "plus") } else { Image(systemName: "plus").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44) }
                }
                .buttonStyle(IconButtonStyle()).accessibilityLabel("Add music")
            }
            Menu {
                // Offline, Edit is hidden (it needs the server).
                if entriesEditable { Button { name = p?.name ?? ""; editing = true } label: { Label("Edit", systemImage: "pencil") } }
                if let p, !p.tracks.isEmpty {
                    Button { for e in p.tracks { player.enqueue(e.track) } } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }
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
                        let nothingHere = app.reachability.offline && !p.tracks.contains { app.downloads.local($0.track.id) != nil }
                        PlayShuffle(name: p.name, context: .playlist(p.id), play: { start(p) }, shuffle: { start(p, shuffled: true) })
                            .disabled(nothingHere).opacity(nothingHere ? 0.4 : 1)
                        Spacer(minLength: 8)
                        DownloadCircle(name: p.name, item: app.downloads.item(.playlist, p.id)) {
                            app.downloads.download(playlist: p, quality: app.settings.downloadQuality.query ?? "original")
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
                        if !app.reachability.offline { recsSection(p).padding(.top, 32) }
                    }
                }
            } else if app.reachability.offline {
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
        if app.reachability.offline {
            let have = Set(p.tracks.map(\.track.id)).filter { app.downloads.local($0) != nil }.count
            return "Playlist · \(have) of \(plural(p.tracks.count, "track")) downloaded"
        }
        return "Playlist · \(countAndLength(p, spoken: spoken))"
    }

    /// Online, the server didn't answer (in time), and the page shows what's saved.
    private var loadFailed: Bool { !app.reachability.offline && app.playlists.openFailed.contains(id) }

    /// Removing and reordering name the server's entries: only on a playlist the server has sent (not one built
    /// from its download, whose entries have no server ids), and not offline.
    private var entriesEditable: Bool { !app.reachability.offline && app.playlists.details[id] != nil }

    /// "3 tracks · 12 min", or just "3 tracks" when there is nothing to time (never "0 sec").
    private func countAndLength(_ p: Playlist, spoken: Bool = false) -> String {
        let s = Int(p.durationInSeconds), count = plural(p.tracks.count, "track")
        return s > 0 ? "\(count)\(spoken ? "," : " ·") \(durationText(s, spoken: spoken))" : count
    }

    private func trackList(_ p: Playlist) -> some View {
        // Entries are kept in position order (Playlists.put).
        let entries = p.tracks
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
        let entries = p.tracks
        return List {
            ForEach(entries, id: \.id) { e in
                HStack(spacing: 12) {
                    Cover(url: app.api?.url((e.artworks ?? app.catalog.artwork(e.track.album.id))?.small), radius: 6).frame(width: 40, height: 40)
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
                                Cover(url: app.api?.url(app.catalog.artwork(t.album.id)?.small), radius: 6).frame(width: 40, height: 40)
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
        let tracks = p.tracks.map(\.track)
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
                    Cover(url: app.api?.url((entry.artworks ?? app.catalog.artwork(t.album.id))?.small), radius: 6).frame(width: 40, height: 40)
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
