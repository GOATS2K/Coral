import SwiftUI
import UIKit

// Album, artist and discography pages. Each page lights the accent with its own cover.

// MARK: Album

struct AlbumView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let id: String
    /// Task 105: the saved details at once, then the server's; a failed load keeps the saved ones.
    @State private var loader = LocalFirst<AlbumDetail>()
    private var detail: AlbumDetail? { loader.value }
    /// nil while loading; empty when Coral hasn't analysed the album (the server answers 404).
    @State private var similar: [Album]?
    @State private var ordered: [Track] = []
    /// The offset is observed only by the views that follow it; `scrolled` changes once per crossing.
    @State private var pageScroll = SheetScroll()
    @State private var scrolled = false
    @State private var reload = 0
    @State private var downloadSheet = false

    init(id: String) { self.id = id }

    #if DEBUG
    /// The page with these details, for shots and previews (`AlbumPageDesign`).
    init(design detail: AlbumDetail) {
        id = detail.id
        let loader = LocalFirst<AlbumDetail>()
        loader.show(local: detail)
        _loader = State(initialValue: loader)
    }
    #endif

    var body: some View {
        let album = detail?.album ?? app.catalog.albumsById[id]
        GeometryReader { geo in
            let w = geo.size.width
            let top = geo.safeAreaInsets.top
            ZStack(alignment: .top) {
                // The glow sits under the art (374) and rides up with the panel (-120).
                OffsetReader(scroll: pageScroll) { y in Wash(glow: accent.glow, height: geo.size.height + top + geo.safeAreaInsets.bottom, glowY: max(-120, 374 - y), page: true) }
                    .ignoresSafeArea()
                // The art sits under the top bar, so the bar never covers it.
                // Offline, the original when the download kept it, else the medium cover cards have cached.
                Cover(url: ImageStore.fullSize(album?.artworks, api: app.api, offline: app.reachability.offline), radius: 0)
                    .frame(width: w, height: w)
                    .clipped()
                    // The glass slides over the art; the art darkens as it is covered.
                    .overlay(OffsetReader(scroll: pageScroll) { y in ArtCover(progress: max(0, y / w)) })
                    .padding(.top, PageBar<AnyView>.height)
                    .accessibilityLabel(album.map { "Cover of \($0.name) by \($0.artistLine)" } ?? "")
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: PageBar<AnyView>.height + w)
                        panel(album)
                            .frame(maxWidth: .infinity, minHeight: geo.size.height - PageBar<AnyView>.height, alignment: .top)
                            .background(alignment: .top) { PanelGlass().padding(.bottom, -1200) }
                    }
                    .pinnedAtTop()
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, v in
                    pageScroll.y = max(0, v)
                    // Frosted once the panel reaches the bar.
                    let s = v > w - 8
                    if s != scrolled { scrolled = s }
                }
                PageBar(back: app.backTitle(.album(id), in: section), title: scrolled ? album?.name : nil, frosted: scrolled, menu: { menu(album) })
                    .overlay { if !scrolled { OfflinePill() } }
            }
            .animation(.easeOut(duration: 0.18), value: scrolled)
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        .sheet(isPresented: $downloadSheet) {
            if let album, let detail { DownloadSheet(album: album, tracks: sorted(detail)) }
        }
        .onAppear { lighting?.lightPage(app.api?.url(album?.artworks?.medium), in: section) }
        // A failed load tries again when the network comes back; a loaded page doesn't.
        .onChange(of: app.reachability.networkReturned) { if !loader.loaded, !app.reachability.offline { reload += 1 } }
        .task(id: "\(reload) \(app.reachability.offline)") {
            guard let api = app.api else { return }
            let local = app.offlineLibrary.detail(id)
            // Offline, the saved details; tracks with no file on the phone are greyed.
            if app.reachability.offline {
                if detail == nil { loader.show(local: local) }
                ordered = detail.map { Track.albumOrder($0.tracks) } ?? []
                return
            }
            let id = id
            async let recs = try? await api.run { try await $0.recommendationsForAlbum(path: .init(albumId: id)).ok.body.json }
            // Task 105: the saved details show at once; the server's replace them, or after 4 s the page keeps them.
            if detail == nil, let local { ordered = []; ordered = sorted(local) }
            await app.loadFirst(loader, local: local) { try await $0.album(path: .init(albumId: id)).ok.body.json }
            if loader.failedWithContent { Log.ui.error("album \(id, privacy: .public): couldn’t load, showing \(detail?.tracks.count ?? 0, privacy: .public) saved tracks") }
            ordered = []
            ordered = detail.map(sorted) ?? []
            if loader.loaded, let detail { app.offlineLibrary.save(detail) }
            lighting?.lightPage(api.url(detail?.artworks?.medium), in: section)
            similar = (await recs ?? []).map(\.album).filter { $0.id != id }
        }
    }

    private func panel(_ album: Album?) -> some View {
        VStack(alignment: .leading, spacing: 0) {
            if let album {
                HStack(alignment: .top, spacing: 12) {
                    VStack(alignment: .leading, spacing: 1) {
                        Text(album.name).font(.title.weight(.bold)).tracking(-0.52)
                            .fixedSize(horizontal: false, vertical: true).accessibilityAddTraits(.isHeader)
                        if let a = mainArtist(album) {
                            Button { app.nav.path.append(.artist(a.id, a.name)) } label: {
                                Text(album.artistLine).font(.callout).foregroundStyle(accent.secondary).multilineTextAlignment(.leading)
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("album-artist")
                        } else if !album.artistLine.isEmpty {
                            // A compilation's line ("Various Artists", or many album artists) is plain text.
                            Text(album.artistLine).font(.callout).foregroundStyle(accent.secondary).multilineTextAlignment(.leading)
                        }
                        AlbumDetailsLine(genre: genre, text: meta(album), spoken: meta(album, spoken: true))
                            .foregroundStyle(accent.secondary).padding(.top, 2)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    FavouriteButton(on: app.favourites.isOn(.album, album.id, server: album.favorited), name: album.name) { app.favourites.set(.album, album.id, !$0) }
                        .padding(.top, -6).padding(.trailing, -10)
                }
                // Under each other when large text leaves no room for one row.
                ViewThatFits(in: .horizontal) {
                    HStack {
                        playShuffle(album, stacked: false)
                        Spacer(minLength: 8)
                        downloadCircle(album)
                    }
                    VStack(alignment: .leading, spacing: 8) {
                        playShuffle(album, stacked: true)
                        downloadCircle(album)
                    }
                }
                .padding(.top, 16)
            }
            if notDownloaded {
                NotDownloaded(noun: "album") { reload += 1 }.padding(.top, 20)
            } else if let detail {
                // The server didn't answer: the saved tracks stay under the notice.
                if loadFailed { LoadFailedNotice { reload += 1 }.padding(.top, 20) }
                tracks(detail).padding(.top, 16)
                if !app.reachability.offline { similarSection.padding(.top, 32) }
            } else if let error = loader.errorMessage {
                PageError(message: error) { reload += 1 }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .padding(.horizontal, 16).padding(.top, 22).padding(.bottom, 32)
    }

    private func playShuffle(_ album: Album, stacked: Bool) -> some View {
        // Offline and not downloaded: nothing of it to play until the server is back.
        PlayShuffle(name: album.name, context: .album(id), play: { start(at: 0) }, shuffle: { start(shuffled: true) }, stacked: stacked)
            .disabled(nothingHere).opacity(nothingHere ? 0.4 : 1)
    }

    /// Downloading needs the server; the circle dims itself offline.
    private func downloadCircle(_ album: Album) -> some View {
        DownloadCircle(name: album.name, item: app.downloads.item(.album, album.id)) { download(album) }
    }

    /// Online, the server didn't answer (in time), and the page shows what's saved.
    private var loadFailed: Bool { !app.reachability.offline && loader.failedWithContent }

    /// Offline, and the album's tracks were never saved on this phone.
    private var notDownloaded: Bool { app.reachability.offline && detail == nil }

    /// Offline with none of the album's tracks on the phone: Play, Shuffle and Download dim.
    private var nothingHere: Bool { app.reachability.offline && !app.downloads.hasAlbum(id) }

    /// The tracks on the phone, in album order.
    private func local(_ d: AlbumDetail) -> [Track] { sorted(d).filter { app.downloads.local($0.id) != nil } }

    private func tracks(_ d: AlbumDetail) -> some View {
        let tracks = sorted(d)
        let discs = Set(tracks.map(\.disc)).count > 1
        // Lazy, so a 70-track album builds only the rows on screen.
        return LazyVStack(spacing: 0) {
            ForEach(Array(tracks.enumerated()), id: \.element.id) { i, t in
                if discs, i == 0 || tracks[i - 1].disc != t.disc {
                    Text("Disc \(t.disc)").font(.footnote.weight(.semibold)).foregroundStyle(accent.secondary)
                        .frame(maxWidth: .infinity, alignment: .leading).padding(.top, i == 0 ? 8 : 22).padding(.bottom, 6)
                        .accessibilityAddTraits(.isHeader)
                }
                AlbumTrackRow(track: t, albumArtist: d.album.artistLine, download: app.downloads.item(.album, id), marked: loadFailed) {
                    if !app.explainGreyed(t) { start(at: i) }
                }
            }
        }
        .overlay(alignment: .top) { Theme.line.frame(height: 1) }
    }

    @ViewBuilder private var similarSection: some View {
        if let similar {
            VStack(alignment: .leading, spacing: 0) {
                PageSectionHeader(title: "Sonically similar")
                if similar.isEmpty {
                    Text("Similar albums appear here after Coral analyses this album.")
                        .font(.subheadline).lineSpacing(4).foregroundStyle(accent.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                        .padding(.trailing, 16)
                } else {
                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                        ForEach(similar) { a in AlbumCard(album: a, tinted: true) }
                    }
                }
            }
        }
    }

    @ViewBuilder private func menu(_ album: Album?) -> some View {
        Button { enqueueAll() } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }.disabled(detail == nil)
        if let album {
            if let item = app.downloads.item(.album, album.id) {
                Button(role: .destructive) { app.downloads.remove(item) } label: {
                    // Remove download is the slashed download glyph; Stop download cancels, so it keeps xmark.circle.
                    if app.downloads.counts(item).complete {
                        Label { Text("Remove download") } icon: { Image("download-slash") }
                    } else {
                        Label("Stop download", systemImage: "xmark.circle")
                    }
                }
            } else {
                Button { download(album) } label: {
                    Label {
                        Text("Download")
                        if let d = detail { Text(byteSize(DownloadFormat.originalBytes(d.tracks))) }
                    } icon: { Image(systemName: "arrow.down.to.line") }
                }
                .disabled(detail == nil)
            }
        }
        if let album, let a = mainArtist(album) {
            Button { app.nav.path.append(.artist(a.id, a.name)) } label: { Label("Go to \(a.name)", systemImage: "person") }
        }
    }

    /// The album artist the header and Go to link to. None on a compilation: type Compilation, or
    /// more than 3 album artists.
    private func mainArtist(_ a: Album) -> ArtistRef? {
        guard !a.isCompilation, let first = a.artists.first, first.name != variousArtists else { return nil }
        return first
    }

    /// Asks for the quality unless New downloads is set to one.
    private func download(_ album: Album) {
        guard let detail else { return }
        if let q = app.settings.downloadQuality.query {
            app.downloads.download(album: album, tracks: sorted(detail), quality: q)
        } else {
            downloadSheet = true
        }
    }

    private func sorted(_ d: AlbumDetail) -> [Track] {
        // Sorted once per load.
        if ordered.count == d.tracks.count { return ordered }
        return Track.albumOrder(d.tracks)
    }

    /// The genre more than half the album's tracks have (each track's own genre), or nil.
    private var genre: String? {
        guard let tracks = detail?.tracks, !tracks.isEmpty else { return nil }
        var count: [String: Int] = [:]
        for t in tracks {
            // A server without the genre split sends multi-value tags as one ("Dancehall; Disco; …");
            // count the first value of each.
            guard let raw = t.genre?.name else { continue }
            let n = String(raw.split(whereSeparator: { ";/,".contains($0) }).first ?? "").trimmingCharacters(in: .whitespaces)
            if !n.isEmpty { count[n, default: 0] += 1 }
        }
        guard let top = count.max(by: { $0.value < $1.value }), top.value * 2 > tracks.count else { return nil }
        return top.key
    }

    private func meta(_ a: Album, spoken: Bool = false) -> String {
        var parts: [String] = []
        if let date = ReleaseDate(a) { parts.append(date.text(spoken: spoken)) }
        if app.reachability.offline {
            // Offline: "14 May 2021 · 3 of 8 tracks downloaded"; without saved details the total isn't known.
            let have = detail.map { local($0).count } ?? 0
            if have > 0 {
                if let all = app.offlineLibrary.details[id]?.tracks.count {
                    parts.append("\(have) of \(plural(all, "track")) downloaded")
                } else {
                    parts.append("\(plural(have, "track")) downloaded")
                }
            }
        } else if let d = detail {
            parts.append(plural(d.tracks.count, "track"))
            let total = d.tracks.reduce(0) { $0 + Int($1.durationInSeconds) }
            if total > 0 { parts.append(durationText(total, spoken: spoken)) }
        }
        return parts.joined(separator: " · ")
    }

    private func start(at i: Int = 0, shuffled: Bool = false) {
        guard let d = detail, !d.tracks.isEmpty else { return }
        let tracks = sorted(d)
        // Offline, shuffle starts on a track that's on the phone.
        let pool = tracks.indices.filter { !app.greyed(track: tracks[$0].id) }
        player.shuffle = shuffled
        player.play(tracks: tracks, at: shuffled ? (pool.randomElement() ?? 0) : i, from: d.name, context: .album(id))
    }

    private func enqueueAll() {
        guard let d = detail else { return }
        for t in app.reachability.offline ? local(d) : sorted(d) { player.enqueue(t) }
    }

}

/// Track row: 13pt number column, 16pt title as tagged, a 13pt artist line when it differs from the album's, 13pt duration.
/// 46pt, 56pt with the second line. The playing track shows the equaliser and an accent title.
private struct AlbumTrackRow: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @Environment(AppModel.self) private var app
    let track: Track
    let albumArtist: String
    var download: Downloads.Item?
    /// When the load failed, every downloaded row is marked, as offline.
    var marked = false
    let action: () -> Void

    @ScaledMetric(relativeTo: .footnote) private var numberWidth: CGFloat = 20

    var body: some View {
        let playing = player.current?.track.id == track.id
        let sub = subtitle
        HStack(spacing: 4) {
        Button(action: action) {
            HStack(spacing: 14) {
                Group {
                    // Playing: bars hsl(h 85% 66%) / hsl(h 35% 36%) in place of the number.
                    if playing { EqBars(paused: player.paused, color: accent.playingBars) } else {
                        // 0 means the file has no track tag; show no number rather than "0".
                        Text(track.trackNumber > 0 ? "\(track.trackNumber)" : "")
                    }
                }
                .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
                .frame(minWidth: numberWidth, alignment: .trailing).fixedSize()
                VStack(alignment: .leading, spacing: 0) {
                    Text(track.title).font(.callout.weight(playing ? .semibold : .regular)).lineLimit(1)
                        .foregroundStyle(playing ? accent.playingText : Theme.fg)
                    if let sub { Text(sub).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1) }
                }
                // The padding sits on the text, so the 44pt ··· doesn't make the row taller.
                .padding(.vertical, 6)
                .frame(maxWidth: .infinity, alignment: .leading)
                TrackDownloadMark(trackId: track.id, item: download, always: marked)
                Text(fmt(Double(track.durationInSeconds))).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
            }
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
            // A 44pt ··· in the secondary colour, 4pt after the duration, its dots at the margin.
            Menu {
                TrackMenuItems(track: track, onAlbumPage: true)
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(playing ? accent.playingText : accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, -10)
            .accessibilityLabel("More options for \(track.title)")
        }
        .frame(minHeight: sub == nil ? 46 : 56)
        // Offline, tracks that aren't on the phone are greyed (tapping one says why).
        .greyed(app.greyed(track: track.id))
        .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
    }

    /// The title stays exactly as tagged ("feat." included); only a track by someone other than the album
    /// artist gets a second line, with its artists.
    private var subtitle: String? {
        track.artistLine != albumArtist ? track.artistLine : nil
    }
}
