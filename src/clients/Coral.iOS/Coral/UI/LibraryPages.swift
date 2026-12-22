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

    var body: some View {
        let album = detail?.album ?? app.albumsById[id]
        GeometryReader { geo in
            let w = geo.size.width
            let top = geo.safeAreaInsets.top
            ZStack(alignment: .top) {
                // The glow sits under the art (374) and rides up with the panel (-120).
                OffsetReader(scroll: pageScroll) { y in Wash(glow: accent.glow, height: geo.size.height + top + geo.safeAreaInsets.bottom, glowY: max(-120, 374 - y), page: true) }
                    .ignoresSafeArea()
                // The art sits under the top bar, so the bar never covers it.
                // Offline, the original when the download kept it, else the medium cover cards have cached.
                Cover(url: ImageStore.fullSize(album?.artworks, api: app.api, offline: app.offline), radius: 0)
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
        .onChange(of: app.networkReturned) { if !loader.loaded, !app.offline { reload += 1 } }
        .task(id: "\(reload) \(app.offline)") {
            guard let api = app.api else { return }
            let local = app.offlineLibrary.detail(id)
            // Offline, the saved details; tracks with no file on the phone are greyed.
            if app.offline {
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
                            Button { app.path.append(.artist(a.id, a.name)) } label: {
                                Text(album.artistLine).font(.callout).foregroundStyle(accent.secondary).multilineTextAlignment(.leading)
                            }
                            .buttonStyle(.plain)
                            .accessibilityIdentifier("album-artist")
                        } else if !album.artistLine.isEmpty {
                            // A compilation's line ("Various Artists", or many album artists) is plain text.
                            Text(album.artistLine).font(.callout).foregroundStyle(accent.secondary).multilineTextAlignment(.leading)
                        }
                        // The genre most tracks share goes first, and truncates before the rest of the line.
                        HStack(spacing: 0) {
                            if let g = genre {
                                Text(g).lineLimit(1).truncationMode(.tail)
                                Text(" · ").fixedSize()
                            }
                            Text(meta(album)).fixedSize()
                        }
                        .font(.footnote).monospacedDigit().foregroundStyle(accent.secondary).padding(.top, 2)
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel([genre, meta(album, spoken: true)].compactMap { $0 }.joined(separator: " · "))
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    FavouriteButton(on: app.favourites.isOn(.album, album.id, server: album.favorited), name: album.name) { app.favourites.set(.album, album.id, !$0) }
                        .padding(.top, -6).padding(.trailing, -10)
                }
                HStack {
                    // Offline and not downloaded: nothing of it to play until the server is back.
                    PlayShuffle(name: album.name, context: .album(id), play: { start(at: 0) }, shuffle: { start(shuffled: true) })
                        .disabled(nothingHere).opacity(nothingHere ? 0.4 : 1)
                    Spacer(minLength: 8)
                    // Downloading needs the server; the circle dims itself offline.
                    DownloadCircle(name: album.name, item: app.downloads.item(.album, album.id)) { download(album) }
                }
                .padding(.top, 16)
            }
            if notDownloaded {
                NotDownloaded(noun: "album") { reload += 1 }.padding(.top, 20)
            } else if let detail {
                // The server didn't answer: the saved tracks stay under the notice.
                if loadFailed { LoadFailedNotice { reload += 1 }.padding(.top, 20) }
                tracks(detail).padding(.top, 16)
                if !app.offline { similarSection.padding(.top, 32) }
            } else if let error = loader.errorMessage {
                PageError(message: error) { reload += 1 }.padding(.top, 20)
            } else {
                Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .padding(.horizontal, 16).padding(.top, 22).padding(.bottom, 32)
    }

    /// Online, the server didn't answer (in time), and the page shows what's saved.
    private var loadFailed: Bool { !app.offline && loader.failedWithContent }

    /// Offline, and the album's tracks were never saved on this phone.
    private var notDownloaded: Bool { app.offline && detail == nil }

    /// Offline with none of the album's tracks on the phone: Play, Shuffle and Download dim.
    private var nothingHere: Bool { app.offline && !app.downloads.hasAlbum(id) }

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
            Button { app.path.append(.artist(a.id, a.name)) } label: { Label("Go to \(a.name)", systemImage: "person") }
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
        if let q = app.downloadQuality.query {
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
        if a.releaseYear > 0 { parts.append(String(a.releaseYear)) }
        if app.offline {
            // Offline: "2021 · 3 of 8 tracks downloaded"; without saved details the total isn't known.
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
        for t in app.offline ? local(d) : sorted(d) { player.enqueue(t) }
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

// MARK: Artist

/// Artist page: name and favourite, Play / Shuffle, the four newest releases, See discography, your most played
/// songs, then Featured in / Remixer in / Appears in rails.
struct ArtistView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    /// The id and name the page was opened with (a saved or queued id may name an artist since merged away).
    let requestedId: String
    let requestedName: String
    @State private var detail: ArtistDetail?
    /// The server answers a merged-away id with the kept artist; once it has, the page is that artist
    /// (title, favourite, download, Discography), corrected without animation.
    private var id: String { detail.map { $0.id.caseInsensitiveCompare(requestedId) == .orderedSame ? requestedId : $0.id } ?? requestedId }
    private var name: String { detail?.name ?? requestedName }

    init(id: String, name: String) { requestedId = id; requestedName = name }
    @State private var error: String?
    @State private var scrolled = false
    @State private var reload = 0
    @State private var mostPlayedShown = 5
    @State private var downloadSheet = false

    var body: some View {
        // Offline everything stays, greyed where nothing is on the phone.
        let offline = app.offline
        let releases = detail?.releases ?? app.artistIndex.byId[id]?.albums ?? []
        // Online the server's Featured in / Remixer in / Appears in; offline the same groups built from the
        // downloads, so an artist offline search finds also has a page with their music.
        let others = detail.map { ReleaseGroup.others($0) }
            ?? (offline ? ReleaseGroup.others(offline: id, own: releases, library: app.offlineLibrary) : [])
        let mostPlayed = app.listening.mostPlayed(artist: id)
        let playable = !offline || releases.contains { app.downloads.hasAlbum($0.id) } || !others.isEmpty
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(glow: accent.glow, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom, glowY: -200, page: true)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 0) {
                        HStack(spacing: 8) {
                            Text(name).font(.largeTitle.weight(.bold)).tracking(-0.68).lineLimit(2)
                                .frame(maxWidth: .infinity, alignment: .leading).accessibilityAddTraits(.isHeader)
                            FavouriteButton(on: app.favourites.isOn(.artist, id, server: detail?.favorited ?? false), name: name) { app.favourites.set(.artist, id, !$0) }
                                .padding(.trailing, -10)
                        }
                        HStack {
                            PlayShuffle(name: name, context: .artist(id), play: { Task { await play(releases, shuffled: false) } },
                                        shuffle: { Task { await play(releases, shuffled: true) } })
                                .disabled(!playable).opacity(playable ? 1 : 0.4)
                            Spacer(minLength: 8)
                            // The album page's download circle, for everything by the artist.
                            DownloadCircle(name: name, item: app.downloads.item(.artist, id)) {
                                // As on the album page: ask for the quality unless Settings set one.
                                if let q = app.downloadQuality.query { downloadArtist(q) } else { downloadSheet = true }
                            }
                        }
                        .padding(.top, 17)
                        if offline, releases.isEmpty, others.isEmpty {
                            NotDownloaded(noun: "artist") { reload += 1 }.padding(.top, 20)
                        }
                        if !releases.isEmpty {
                            PageSectionHeader(title: "Releases").padding(.top, 13)
                            ForEach(ReleaseGroup.newest(releases).prefix(4)) { a in
                                ReleaseRow(album: a, subtitle: ReleaseGroup.kindYear(a), art: 64)
                            }
                            GlassPill(title: "See discography") { app.path.append(.discography(id, name)) }
                                .frame(maxWidth: .infinity).padding(.top, 12)
                        }
                        if !mostPlayed.isEmpty {
                            PageSectionHeader(title: "Your most played").padding(.top, releases.isEmpty ? 13 : 32)
                            ForEach(Array(mostPlayed.prefix(mostPlayedShown).enumerated()), id: \.element.id) { i, t in
                                MostPlayedRow(rank: i + 1, track: t) { if !app.explainGreyed(t) { start(mostPlayed, at: i) } }
                            }
                            if mostPlayed.count > mostPlayedShown {
                                GlassPill(title: "Show more") { withAnimation(.easeOut(duration: 0.2)) { mostPlayedShown += 5 } }
                                    .frame(maxWidth: .infinity).padding(.top, 12)
                            }
                        }
                        ForEach(Array(others.enumerated()), id: \.element.title) { i, g in
                            VStack(alignment: .leading, spacing: 0) {
                                PageSectionHeader(title: g.title) { app.path.append(.discography(id, name, filter: g.title)) }
                                AlbumRail(albums: g.albums, small: true, margin: 16, tinted: true, subtitle: { a in
                                    [a.artistLine, yearText(a)].filter { !$0.isEmpty }.joined(separator: " · ")
                                })
                            }
                            // The first section under Play/Shuffle sits 13pt down, as Releases; 32 between.
                            .padding(.top, i == 0 && releases.isEmpty && mostPlayed.isEmpty ? 13 : 32)
                        }
                        if let error, !offline { PageError(message: error) { self.error = nil; reload += 1 }.padding(.top, 20) }
                        if releases.isEmpty, detail == nil, error == nil, !offline {
                            Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
                        }
                    }
                    // The last row rests above BottomScrim (190pt).
                    .padding(.horizontal, 16).padding(.top, 3).padding(.bottom, 190)
                }
                .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 44 } action: { _, v in
                    withAnimation(.easeOut(duration: 0.18)) { scrolled = v }
                }
                .safeAreaInset(edge: .top, spacing: 0) {
                    PageBar(back: app.backTitle(.artist(requestedId, requestedName), in: section), title: scrolled ? name : nil, frosted: scrolled, menu: { menu(releases) })
                }
            }
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        .sheet(isPresented: $downloadSheet) {
            DownloadSheet(title: name, tracks: nil) { downloadArtist($0) }
        }
        .onAppear { lighting?.lightPage(app.api?.url(Self.cover(releases)?.medium), in: section) }
        .task(id: "\(reload) \(app.offline)") {
            guard !app.offline else { return }
            do { detail = try await app.api?.run { try await $0.artist(path: .init(artistId: requestedId)).ok.body.json }; error = nil } catch { self.error = error.localizedDescription }
            if let d = detail { lighting?.lightPage(app.api?.url(Self.cover(d.releases)?.medium), in: section) }
        }
    }

    /// The newest release with a cover lights the page, and its discography.
    static func cover(_ releases: [Album]) -> Artwork? {
        ReleaseGroup.newest(releases).first { $0.artworks != nil }?.artworks
    }

    @ViewBuilder private func menu(_ releases: [Album]) -> some View {
        Button { app.path.append(.discography(id, name)) } label: { Label("Discography", systemImage: "square.grid.2x2") }
        Button { Task { await play(releases, shuffled: false, enqueue: true) } } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }
    }


    private func start(_ tracks: [Track], at i: Int) {
        player.shuffle = false
        player.play(tracks: tracks, at: i, from: name, context: .artist(id))
    }

    /// Plays everything the artist released, newest first; shuffle mixes all of it.
    private func downloadArtist(_ quality: String) {
        app.downloads.download(artist: id, name: name, artwork: ArtistView.cover(detail?.releases ?? []), quality: quality)
    }

    private func play(_ releases: [Album], shuffled: Bool, enqueue: Bool = false) async {
        guard let api = app.api, !releases.isEmpty || app.offline else { return }
        let ordered = ReleaseGroup.newest(releases)
        if app.offline {
            // The downloaded tracks of each release, newest release first.
            // Then the artist's own downloaded tracks on albums they only appear in.
            let elsewhere = ReleaseGroup.others(offline: id, own: ordered, library: app.offlineLibrary).flatMap(\.albums)
            let tracks = ordered.flatMap { app.offlineLibrary.tracks(album: $0.id) }
                + elsewhere.flatMap { a in app.offlineLibrary.tracks(album: a.id).filter { $0.artists.contains { $0.id == id } } }
            guard !tracks.isEmpty else { return }
            if enqueue { return tracks.forEach { player.enqueue($0) } }
            player.shuffle = shuffled
            return player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : 0, from: name, context: .artist(id))
        }
        let details = await withTaskGroup(of: (Int, AlbumDetail?).self) { g in
            for (i, a) in ordered.prefix(30).enumerated() { g.addTask { (i, try? await api.run { try await $0.album(path: .init(albumId: a.id)).ok.body.json }) } }
            var out: [(Int, AlbumDetail?)] = []
            for await r in g { out.append(r) }
            return out.sorted { $0.0 < $1.0 }.compactMap(\.1)
        }
        let tracks = details.flatMap { d in Track.albumOrder(d.tracks) }
        guard !tracks.isEmpty else { return }
        if enqueue { return tracks.forEach { player.enqueue($0) } }
        player.shuffle = shuffled
        player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : 0, from: name, context: .artist(id))
    }
}

/// Most played row: rank, 44pt art, 16pt title over a 13pt album name, More options.
private struct MostPlayedRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let rank: Int
    let track: Track
    let action: () -> Void
    private var playing: Bool { player.current?.track.id == track.id }

    var body: some View {
        HStack(spacing: 12) {
            Button(action: action) {
                HStack(spacing: 12) {
                    // The playing track shows bars and the accent title, keyed to the current track.
                    Group {
                        if playing { EqBars(paused: player.paused, color: accent.playingBars) } else {
                            Text("\(rank)").font(.subheadline).monospacedDigit().foregroundStyle(accent.secondary)
                        }
                    }
                    .frame(width: 18)
                    Cover(url: app.api?.url(app.artwork(track.album.id)?.small), radius: 6).frame(width: 44, height: 44)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(track.title).font(.callout.weight(playing ? .semibold : .regular)).lineLimit(1)
                            .foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text(track.album.name).font(.footnote).foregroundStyle(accent.secondary).lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .padding(.vertical, 6).frame(minHeight: 60)
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityLabel("\(rank). \(track.title), \(track.album.name)\(playing ? ", Playing" : "")")
            .accessibilityAddTraits(playing ? .isSelected : [])
            .greyed(app.greyed(track: track.id))
            Menu {
                TrackMenuItems(track: track)
            } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(playing ? accent.playingDots : accent.secondary)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg)
            .padding(.trailing, 4)
            .accessibilityLabel("More options for \(track.title)")
        }
    }
}

private func yearText(_ a: Album) -> String { a.releaseYear > 0 ? String(a.releaseYear) : "" }

/// The artist's releases split the way the artist page and Discography show them.
struct ReleaseGroup {
    let title: String
    let albums: [Album]

    private static func kindOrder(_ a: Album) -> Int {
        switch a.type { case .ep, .miniAlbum: 1; case .single: 2; default: 0 }
    }

    /// Newest year first, then albums, EPs, singles, then title.
    static func newest(_ releases: [Album]) -> [Album] {
        releases.sorted {
            let y0 = $0.releaseYear, y1 = $1.releaseYear
            if y0 != y1 { return y0 > y1 }
            if kindOrder($0) != kindOrder($1) { return kindOrder($0) < kindOrder($1) }
            return $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending
        }
    }

    static func own(_ releases: [Album]) -> [ReleaseGroup] {
        let sorted = newest(releases)
        return [ReleaseGroup(title: "Albums", albums: sorted.filter { kindOrder($0) == 0 }),
                ReleaseGroup(title: "EPs", albums: sorted.filter { kindOrder($0) == 1 }),
                ReleaseGroup(title: "Singles", albums: sorted.filter { kindOrder($0) == 2 })].filter { !$0.albums.isEmpty }
    }

    /// Offline: downloaded albums the artist is credited on but isn't the album artist of, in the section
    /// the server would put them in (LibraryService.GetArtist, deduplicated as `others`), so an album is never in
    /// different sections online and offline. The server keeps Main for the album artist and makes any other track
    /// credit Guest: a non-compilation is Featured in (or Remixer in for a remix credit only); a compilation is
    /// Remixer in when the artist remixed on it, else Appears in.
    @MainActor static func others(offline artist: String, own: [Album], library: OfflineLibrary) -> [ReleaseGroup] {
        var seen = Set(own.map(\.id))
        var featured: [Album] = [], remixer: [Album] = [], appears: [Album] = []
        for a in newest(library.albums(crediting: artist)) where seen.insert(a.id).inserted {
            let roles = Set(library.tracks(album: a.id).flatMap { $0.artists.filter { $0.id == artist }.map(\.role) })
            let credited = roles.contains(.main) || roles.contains(.guest)
            // The server's test: type Compilation or the tag flag. The display rule of 4+ artists does not apply.
            if a.type == .compilation { if roles.contains(.remixer) { remixer.append(a) } else { appears.append(a) } }
            else if credited { featured.append(a) }
            else { remixer.append(a) }
        }
        return [ReleaseGroup(title: "Featured in", albums: featured), ReleaseGroup(title: "Remixer in", albums: remixer),
                ReleaseGroup(title: "Appears in", albums: appears)].filter { !$0.albums.isEmpty }
    }

    static func others(_ d: ArtistDetail) -> [ReleaseGroup] {
        var seen = Set(d.releases.map(\.id))
        func fresh(_ a: [Album]) -> [Album] { newest(a).filter { seen.insert($0.id).inserted } }
        return [ReleaseGroup(title: "Featured in", albums: fresh(d.featuredIn)),
                ReleaseGroup(title: "Remixer in", albums: fresh(d.remixerIn)),
                ReleaseGroup(title: "Appears in", albums: fresh(d.inCompilation))].filter { !$0.albums.isEmpty }
    }

    static func typeLabel(_ a: Album) -> String {
        switch a.type {
        case .ep, .miniAlbum: "EP"
        case .single: "Single"
        case .compilation: "Compilation"
        default: "Album"
        }
    }

    /// "EP · 2022"
    static func kindYear(_ a: Album) -> String {
        [typeLabel(a), yearText(a)].filter { !$0.isEmpty }.joined(separator: " · ")
    }
}

// MARK: Discography

/// Discography: every type by default, in sections (Albums, EPs, Singles, Featured in, Remixer in,
/// Appears in), newest first. Chips only filter: picking one collapses the row to ✕ and that chip. A chip shows
/// only for a group with releases; with a single group there are no chips.
struct DiscographyView: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let id: String
    let name: String
    @State var filter: String
    /// The filter the page was opened with: its route in the path, for the back title (the chip changes `filter`).
    private let opened: String
    @State private var detail: ArtistDetail?
    @State private var error: String?
    @State private var oldestFirst = false
    @State private var reload = 0
    @State private var scrolled = false
    /// Grid or list, remembered for the whole app.
    @AppStorage("libraryLayout") private var layout = "list"

    init(id: String, name: String, filter: String = "All") {
        self.id = id; self.name = name; opened = filter; _filter = State(initialValue: filter)
    }

    var body: some View {
        // Offline, the library's releases (greyed where nothing is on the phone).
        let offline = app.offline
        let own = detail.map { ReleaseGroup.own($0.releases) } ?? ReleaseGroup.own(app.artists.first { $0.id == id }?.albums ?? [])
        let groups = own + (detail.map { ReleaseGroup.others($0) }
            ?? (offline ? ReleaseGroup.others(offline: id, own: app.artists.first { $0.id == id }?.albums ?? [], library: app.offlineLibrary) : []))
        let shown = (filter == "All" ? groups : groups.filter { $0.title == filter })
            .map { g in ReleaseGroup(title: g.title, albums: oldestFirst ? g.albums.reversed() : g.albums) }
        let isOwn = Set(own.flatMap(\.albums).map(\.id))
        // Own releases "EP · 2022"; Featured in and Remixer in "Main Artist · 2023"; Appears in "Compilation · 2022".
        let subtitle: (String, Album) -> String = { group, a in
            if isOwn.contains(a.id) { return ReleaseGroup.kindYear(a) }
            let lead = group == "Appears in" ? "Compilation" : a.artistLine
            return [lead, yearText(a)].filter { !$0.isEmpty }.joined(separator: " · ")
        }
        GeometryReader { geo in
            ZStack(alignment: .top) {
                Wash(glow: accent.glow, height: geo.size.height + geo.safeAreaInsets.top + geo.safeAreaInsets.bottom, glowY: -200, page: true)
                    .ignoresSafeArea()
                ScrollView(showsIndicators: false) {
                    VStack(alignment: .leading, spacing: 0) {
                        Text("Discography").font(.largeTitle.weight(.bold)).tracking(-0.68).accessibilityAddTraits(.isHeader)
                        ScrollView(.horizontal, showsIndicators: false) {
                            HStack(spacing: 8) {
                                if filter == "All" {
                                    // No chips when there's only one group, so a filter is never empty or pointless.
                                    if groups.count > 1 { ForEach(groups, id: \.title) { g in chip(g.title) } }
                                } else {
                                    clearChip
                                    chip(filter)
                                }
                            }
                            .padding(.horizontal, 16)
                        }
                        // The chips keep 44pt hit targets but draw 34pt: take the difference back.
                        .padding(.horizontal, -16).padding(.top, 12 - 5).padding(.bottom, -5)
                        ForEach(shown, id: \.title) { g in
                            VStack(alignment: .leading, spacing: 0) {
                                PageSectionHeader(title: g.title)
                                if layout == "grid" {
                                    LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                                        ForEach(g.albums) { a in AlbumCard(album: a, subtitle: subtitle(g.title, a), tinted: true) }
                                    }
                                } else {
                                    LazyVStack(spacing: 0) {
                                        ForEach(g.albums) { a in ReleaseRow(album: a, subtitle: subtitle(g.title, a), art: 72) }
                                    }
                                }
                            }
                            .padding(.top, 24)
                        }
                        if offline, groups.isEmpty { NotDownloaded(noun: "artist") { reload += 1 }.padding(.top, 20) }
                        if let error, !offline { PageError(message: error) { self.error = nil; reload += 1 }.padding(.top, 20) }
                        if detail == nil, error == nil, !offline { Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30) }
                    }
                    // The last row rests above BottomScrim (190pt).
                    .padding(.horizontal, 16).padding(.top, 3).padding(.bottom, 190)
                }
                .onScrollGeometryChange(for: Bool.self) { $0.contentOffset.y + $0.contentInsets.top > 44 } action: { _, v in
                    withAnimation(.easeOut(duration: 0.18)) { scrolled = v }
                }
                .safeAreaInset(edge: .top, spacing: 0) {
                    PageBar(back: app.backTitle(.discography(id, name, filter: opened), in: section), title: scrolled ? "Discography" : nil, frosted: scrolled, trailing: { controls })
                }
            }
        }
        .overlay(alignment: .bottom) { BottomScrim() }
        .toolbar(.hidden, for: .navigationBar)
        .onAppear { lighting?.lightPage(app.api?.url(ArtistView.cover(app.artists.first { $0.id == id }?.albums ?? [])?.medium), in: section) }
        .task(id: "\(reload) \(app.offline)") {
            guard !app.offline else { return }
            do { detail = try await app.api?.run { try await $0.artist(path: .init(artistId: id)).ok.body.json }; error = nil } catch { self.error = error.localizedDescription }
            if let d = detail { lighting?.lightPage(app.api?.url(ArtistView.cover(d.releases)?.medium), in: section) }
        }
    }

    private func chip(_ title: String) -> some View {
        let on = filter == title
        let light = scheme == .light
        return Button { withAnimation(.easeOut(duration: 0.18)) { filter = title } } label: {
            Text(title).font(.subheadline.weight(.semibold))
                .foregroundStyle(on ? (light ? Color.white : Theme.onCoral) : Theme.fg)
                .padding(.horizontal, 14).padding(.vertical, 4).frame(minHeight: 34)
                .background(Capsule().fill(on ? AnyShapeStyle(accent.pageCoral) : AnyShapeStyle(PagePill.fill(light))))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: on), lineWidth: 1))
                .frame(minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .accessibilityAddTraits(on ? .isSelected : [])
    }

    /// ✕ goes back to every release.
    private var clearChip: some View {
        let light = scheme == .light
        return Button { withAnimation(.easeOut(duration: 0.18)) { filter = "All" } } label: {
            Image(systemName: "xmark").font(.system(size: 14, weight: .semibold)).foregroundStyle(Theme.fg)
                .frame(width: 34, height: 34)
                .background(Circle().fill(PagePill.fill(light)))
                .overlay(Circle().strokeBorder(PagePill.sheen(light), lineWidth: 1))
                .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .padding(.horizontal, -5)
        .accessibilityLabel("Show all releases")
    }

    /// Sort, then the grid/list switch in a glass capsule.
    private var controls: some View {
        HStack(spacing: 4) {
            Button { oldestFirst.toggle() } label: {
                Image(systemName: "arrow.up.arrow.down").font(.system(size: 18, weight: .medium)).frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle())
            .accessibilityLabel(oldestFirst ? "Sort: oldest first" : "Sort: newest first")
            HStack(spacing: 2) {
                segment("square.grid.2x2", "grid", "Grid")
                segment("layout-list", "list", "List")
            }
            .padding(4)
            .background(LgGlass())
        }
    }

    private func segment(_ symbol: String, _ value: String, _ label: String) -> some View {
        let on = layout == value
        let light = scheme == .light
        return Button { layout = value } label: {
            Group {
                if symbol == "layout-list" {
                    Image(symbol).resizable().renderingMode(.template).frame(width: 20, height: 20)
                } else {
                    Image(systemName: symbol).font(.system(size: 17, weight: .medium))
                }
            }
            .foregroundStyle(Theme.fg)
                .frame(width: 44, height: 36)
                .background(Capsule().fill(on ? AnyShapeStyle(PagePill.fill(light)) : AnyShapeStyle(Color.clear)))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light, hidden: !on), lineWidth: 1))
        }
        .buttonStyle(PressStyle())
        .accessibilityLabel(label)
        .accessibilityAddTraits(on ? .isSelected : [])
    }
}

/// Release row: cover (64pt on the artist page, 72pt in the discography) with the card shadow, 17pt title,
/// 15pt kind · year, 8pt above and below the cover, no separator.
private struct ReleaseRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let album: Album
    let subtitle: String
    let art: CGFloat
    var body: some View {
        Button { app.path.append(.album(album.id)) } label: {
            HStack(spacing: 14) {
                Cover(url: app.api?.url(album.artworks?.small), radius: 10, cardShadow: true).frame(width: art, height: art)
                VStack(alignment: .leading, spacing: 0) {
                    Text(album.name).font(.body).lineLimit(1)
                    LeadYear(text: subtitle).font(.subheadline).foregroundStyle(accent.secondary)
                }
                .frame(maxWidth: .infinity, alignment: .leading)
            }
            .frame(height: art + 16)
            .contentShape(Rectangle())
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(album.name), \(subtitle)")
        .greyed(app.greyed(album: album.id))
    }
}

/// Glass pill (See discography, Show more): 40pt, 15pt semibold.
private struct GlassPill: View {
    @Environment(\.colorScheme) private var scheme
    let title: String
    let action: () -> Void
    var body: some View {
        let light = scheme == .light
        Button(action: action) {
            Text(title).font(.subheadline.weight(.semibold)).foregroundStyle(Theme.fg)
                .padding(.horizontal, 20).padding(.vertical, 4).frame(minHeight: 40)
                .background(Capsule().fill(PagePill.fill(light)))
                .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
                .frame(minHeight: 44).contentShape(Rectangle())
        }
        .buttonStyle(PressStyle())
        .padding(.vertical, -2)
    }
}

// MARK: Shared pieces

/// Track menu, one group: Play next, Add to queue, Start radio, Add to playlist, Download, Add to favourites,
/// Go to the artist.
/// Play next, Add to playlist and Download wait for their features; the rest are here.
struct TrackMenuItems: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    let track: Track
    /// On the track's own album page, where Go to album would go nowhere.
    var onAlbumPage = false
    /// A More like this row: Like and Dislike for what it was recommended from open the last group (task 324).
    var rate: RateContext? = nil

    /// Play next, Add to queue, Start radio, Add to playlist, Download, Add to favourites, then the
    /// album and artists, then Track details, then Don't recommend this track.
    var body: some View {
        let favourite = app.favourites.track(track)
        Button {
            let id = player.playNext(track)
            app.queueNotice = QueueNotice(artwork: app.artwork(track.album.id), text: "Playing next", undo: id)
        } label: { Label("Play next", systemImage: "text.line.first.and.arrowtriangle.forward") }
        Button {
            let id = player.enqueue(track)
            app.queueNotice = QueueNotice(artwork: app.artwork(track.album.id), text: "Added to queue", undo: id)
        } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }
        // After Add to queue. Offline a tap says why. It is not greyed: a
        // system menu only dims a disabled item, which takes no tap (checked on the simulator, task 148).
        Button { app.startRadio(track, player: player) } label: { Label("Start radio", systemImage: "dot.radiowaves.left.and.right") }
        Button { app.nowPlayingOpen = false; app.addToPlaylist = track } label: { Label("Add to playlist", systemImage: "text.badge.plus") }
        if app.downloads.local(track.id) == nil {
            Button {
                if app.explainOfflineDownload() { return }
                // New downloads = Ask: choose the quality, as for albums and artists.
                if let q = app.downloadQuality.query {
                    app.downloads.download(track: track, artwork: app.artwork(track.album.id), quality: q)
                } else { app.nowPlayingOpen = false; app.downloadTrack = track }
            } label: { Label("Download", systemImage: "arrow.down.to.line") }
        } else {
            // No confirmation: it can be downloaded again.
            Button { app.downloads.removeTrack(track.id) } label: { Label { Text("Remove download") } icon: { Image("download-slash") } }
        }
        Button { app.favourites.set(.track, track.id, !favourite) } label: {
            Label(favourite ? "Remove from favourites" : "Add to favourites", systemImage: favourite ? "heart.slash" : "heart")
        }
        // Fixed labels in every track menu, "Go to album" above "Go to artist", never the
        // names. Go to album closes the player first, and isn't on the album's own page.
        if !onAlbumPage {
            Button { app.nowPlayingOpen = false; app.path.append(.album(track.album.id)) } label: {
                // The album glyph: the Albums tab's icon.
                Label { Text("Go to album") } icon: { Image("menu-albums") }
            }
        }
        // Every credited artist, guests and remixers too (as Now playing's More options), each with their role.
        let artists = track.creditedArtists
        if artists.count == 1, let a = artists.first {
            Button { go(a.id, a.name) } label: { Label("Go to artist", systemImage: "person") }
        } else if artists.count > 1 {
            // Several artists open a submenu (the system draws its trailing chevron).
            Menu {
                ForEach(artists, id: \.id) { a in
                    Button { go(a.id, a.name) } label: { Text(a.name); Text(a.role.rawValue) }
                }
            } label: { Label("Go to artist", systemImage: "person") }
        }
        // Track details: key, BPM and mood, in its own group before Don't recommend (as on web).
        Divider()
        Button { app.trackDetails = track } label: { Label("Track details", systemImage: "pianokeys") }
        // Don't recommend / Recommend again: the last group. Offline the tap says why nothing changes. A system
        // menu draws no greyed item that still taps (opacity is ignored; only .disabled dims), so it looks as online.
        Divider()
        if let rate { RateMenuItems(track: track, context: rate) }
        let hidden = app.recommendations.isHidden(track.id)
        Button {
            if hidden { app.recommendations.recommendAgain(track, player: player) } else { app.recommendations.hide(track, player: player) }
        } label: {
            Label(hidden ? "Recommend this track again" : "Don’t recommend this track", systemImage: hidden ? "sparkles" : "circle.slash")
        }
    }

    private func go(_ id: String, _ name: String) { app.nowPlayingOpen = false; app.path.append(.artist(id, name)) }



}

/// Navigation bar: back button carrying the previous page's title (in the accent), an optional inline
/// title, and More options or page controls. Frosted with a hairline once content is under it.
struct PageBar<Trailing: View>: View {
    /// The bar's height under the status bar.
    static var height: CGFloat { 44 }
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    let back: String
    let title: String?
    let frosted: Bool
    let trailing: Trailing
    @State private var backWidth: CGFloat = 0
    @State private var trailingWidth: CGFloat = 0
    @State private var titleWidth: CGFloat = 0
    @State private var barWidth: CGFloat = 0
    /// The back label is shown in full when it fits. With an inline title, it gets what the centred title
    /// leaves free, and at least 110pt.
    private var leadingWidth: CGFloat {
        guard title != nil else { return 30 + backWidth }
        return min(max(110, (barWidth - 16 - titleWidth) / 2 - 4), 30 + backWidth)
    }

    init(back: String, title: String?, frosted: Bool, @ViewBuilder menu: () -> some View) where Trailing == AnyView {
        self.back = back; self.title = title; self.frosted = frosted
        let items = menu()
        trailing = AnyView(Menu { items } label: {
            Image(systemName: "ellipsis").font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44)
        }
        .tint(Theme.fg)
        .accessibilityLabel("More options"))
    }

    init(back: String, title: String?, frosted: Bool, @ViewBuilder trailing: () -> Trailing) {
        self.back = back; self.title = title; self.frosted = frosted; self.trailing = trailing()
    }

    var body: some View {
        let light = scheme == .light
        // The inline title is centred on the screen, clear of the wider of the back button and the trailing controls.
        ZStack {
            Text(title ?? "").font(.headline).lineLimit(1)
                // With no title the back label can be wider than half the bar; padding by it would widen the page.
                .padding(.horizontal, title == nil ? 0 : max(leadingWidth, trailingWidth) + 4)
                .background {
                    Text(title ?? "").font(.headline).fixedSize().hidden()
                        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { titleWidth = $0 }
                }
                .accessibilityAddTraits(.isHeader).accessibilityHidden(title == nil)
            HStack(spacing: 0) {
                Button { let stack = app.stacks[section]!; if !stack.routes.isEmpty { stack.routes.removeLast() } } label: {
                    HStack(spacing: 0) {
                        Image(systemName: "chevron.left").font(.system(size: 19, weight: .medium)).frame(width: 30, height: 44)
                        Text(back).font(.body).lineLimit(1)
                    }
                    // Tracks, Recently played: the back label in the page's text colour.
                    .foregroundStyle(Theme.fg)
                    // As wide as the label; it truncates only when the trailing controls need the room.
                    .frame(maxWidth: leadingWidth, alignment: .leading)
                    .background(alignment: .leading) {
                        Text(back).font(.body).fixedSize().hidden()
                            .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { backWidth = $0 }
                    }
                    .contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Back to \(back)")
                Spacer(minLength: 0)
                trailing.foregroundStyle(Theme.fg)
                    .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { trailingWidth = $0 }
            }
        }
        .padding(.horizontal, 8)
        .frame(height: 44)
        .frame(maxWidth: .infinity)
        .onGeometryChange(for: CGFloat.self) { $0.size.width } action: { barWidth = $0 }
        .background {
            if frosted {
                Rectangle().fill(.ultraThinMaterial)
                    .overlay(light ? Color(UIColor(hex: 0xE3E9EF)).opacity(0.6) : Color(UIColor(hex: 0x0F1318)).opacity(0.55))
                    .overlay(alignment: .bottom) { (light ? Color(UIColor(hex: 0x111821)).opacity(0.12) : Color.white.opacity(0.14)).frame(height: 0.5) }
                    .ignoresSafeArea(edges: .top)
                    .transition(.opacity)
            }
        }
    }
}

extension View {
    /// The panel under a cover can't be pulled down off the art: pulling past the top holds the content still.
    func pinnedAtTop() -> some View {
        visualEffect { content, proxy in
            content.offset(y: -max(0, proxy.frame(in: .scrollView(axis: .vertical)).minY))
        }
    }
}

/// Title 2 section header (22/28 bold) with an optional "See all ›".
struct PageSectionHeader: View {
    @Environment(Accent.self) private var accent
    let title: String
    var seeAll: (() -> Void)? = nil
    var body: some View {
        HStack {
            Text(title).font(.title2.weight(.bold)).tracking(-0.22).accessibilityAddTraits(.isHeader)
            Spacer()
            if let seeAll {
                Button(action: seeAll) {
                    HStack(spacing: 2) {
                        Text("See all")
                        Image(systemName: "chevron.right").font(.system(size: 12, weight: .semibold))
                    }
                    .font(.system(size: 15)).foregroundStyle(accent.secondary)
                    .frame(minHeight: 44).padding(.leading, 12).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
                // The 44pt target overflows the 28pt header row, so the title sits where it would
                // without the link.
                .padding(.vertical, -8)
                .accessibilityLabel("See all \(title)")
            }
        }
        .padding(.vertical, 4).frame(minHeight: 28)
        .padding(.bottom, 12)
    }
}

/// Play in the accent, Shuffle in glass; 44pt pills, 17pt semibold.
struct PlayShuffle: View {
    @Environment(Accent.self) private var accent
    @Environment(\.colorScheme) private var scheme
    @Environment(Player.self) private var player
    let name: String
    /// On the page the queue was started from, Play shows Pause while playing and resumes in place while paused.
    var context: PlaybackContext? = nil
    let play: () -> Void
    let shuffle: () -> Void
    /// Two equal pills across the page.
    var fill = false
    var body: some View {
        let light = scheme == .light
        HStack(spacing: fill ? 12 : 8) {
            // A More like this pick or autoplay isn't this page's playback any more.
            let here = context != nil && player.context == context && player.current != nil && player.current?.auto != true
            let pause = here && !player.paused
            Button { here ? player.toggle() : play() } label: {
                HStack(spacing: 8) {
                    Image(systemName: pause ? "pause.fill" : "play.fill").font(.footnote)
                    Text(pause ? "Pause" : "Play").lineLimit(1).minimumScaleFactor(0.7)
                }
                    .frame(maxWidth: fill ? .infinity : nil)
                    .foregroundStyle(light ? Color.white : Theme.onCoral)
                    .modifier(PagePill())
                    .background(Capsule().fill(accent.pageCoral).shadow(color: accent.pageCoralGlow, radius: 9, y: 6))
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel("\(pause ? "Pause" : "Play") \(name)")
            Button(action: shuffle) {
                HStack(spacing: 8) { Image(systemName: "shuffle").font(.subheadline.weight(.medium)); Text("Shuffle").lineLimit(1).minimumScaleFactor(0.7) }
                    .frame(maxWidth: fill ? .infinity : nil)
                    .foregroundStyle(Theme.fg)
                    .modifier(PagePill())
                    .background(Capsule().fill(PagePill.fill(light)))
                    .overlay(Capsule().strokeBorder(PagePill.sheen(light), lineWidth: 1))
            }
            .buttonStyle(PressStyle())
            .accessibilityLabel("Shuffle \(name)")
        }
    }
}

struct PagePill: ViewModifier {
    func body(content: Content) -> some View {
        content.font(.headline)
            .padding(.leading, 16).padding(.trailing, 20).padding(.vertical, 6).frame(minHeight: 44)
    }
    /// On dark, white .13 over an rgba(10,12,16,.20) layer, so text passes over a bright Wash.
    /// The two layers flattened into one: alpha 1 − .87 × .8 = .304, colour (.13 × 255 + .174 × ink) / .304.
    static let darkGlass = Color(red: 114.8 / 255, green: 115.9 / 255, blue: 118.2 / 255).opacity(0.304)
    /// Glass pill: white .13 (over the dark layer) on dark, ink .07 on light.
    static func fill(_ light: Bool) -> Color {
        light ? Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255).opacity(0.07) : darkGlass
    }
    /// Settings' Done and the Queue's Shuffle/Clear: white .13 (over the dark layer) on dark, ink .091 on light.
    static func glass(_ light: Bool) -> Color {
        light ? Color(red: 17 / 255, green: 24 / 255, blue: 33 / 255).opacity(0.091) : darkGlass
    }
    /// Their lit edge: white .18 on dark, white .8 on light.
    static func glassEdge(_ light: Bool) -> LinearGradient {
        LinearGradient(colors: [Color.white.opacity(light ? 0.8 : 0.18), .clear], startPoint: .top, endPoint: .center)
    }
    /// The lit top edge.
    static func sheen(_ light: Bool, hidden: Bool = false) -> LinearGradient {
        LinearGradient(colors: [Color.white.opacity(hidden ? 0 : light ? 0.6 : 0.18), .clear], startPoint: .top, endPoint: .center)
    }
}

struct FavouriteButton: View {
    @Environment(Accent.self) private var accent
    let on: Bool
    let name: String
    let toggle: (Bool) -> Void
    var body: some View {
        Button { toggle(on) } label: {
            Image(systemName: on ? "heart.fill" : "heart").font(.system(size: 15, weight: .medium))
                .foregroundStyle(on ? accent.pageCoral : Theme.fg).frame(width: 44, height: 44)
        }
        .buttonStyle(IconButtonStyle())
        .accessibilityLabel(on ? "Remove \(name) from favourites" : "Add \(name) to favourites")
    }
}

/// Scrim over the top of full-bleed art: 170pt, rgba(8,10,14) at .66 / .46 / .18 / 0.
struct ArtScrim: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        if scheme == .light {
            // Light mode: a soft scrim so the light status bar reads on any cover.
            LinearGradient(stops: [.init(color: .black.opacity(0.42), location: 0), .init(color: .black.opacity(0.18), location: 0.5),
                                   .init(color: .black.opacity(0), location: 1)], startPoint: .top, endPoint: .bottom)
                .frame(height: 120).allowsHitTesting(false)
        } else {
            dark
        }
    }
    private var dark: some View {
        let c = Color(red: 8 / 255, green: 10 / 255, blue: 14 / 255)
        return LinearGradient(stops: [.init(color: c.opacity(0.66), location: 0), .init(color: c.opacity(0.46), location: 0.32),
                                      .init(color: c.opacity(0.18), location: 0.66), .init(color: c.opacity(0), location: 1)],
                              startPoint: .top, endPoint: .bottom)
            .frame(height: 170)
            .allowsHitTesting(false)
    }
}

/// Content fades into the ground behind the mini player and tab bar.
struct BottomScrim: View {
    @Environment(\.colorScheme) private var scheme
    var body: some View {
        let g = scheme == .light ? Color(UIColor(hex: 0xE3E9EF)) : Color(UIColor(hex: 0x0F1318))
        LinearGradient(stops: [.init(color: g.opacity(0), location: 0), .init(color: g.opacity(0.7), location: 0.55),
                               .init(color: g.opacity(0.9), location: 1)], startPoint: .top, endPoint: .bottom)
            .frame(height: 190)
            .ignoresSafeArea(edges: .bottom)
            .allowsHitTesting(false)
            .accessibilityHidden(true)
    }
}

/// Task 105: a page couldn't reach the server (or not in time) and shows what's on the phone under this.
/// The page error's type: 15pt subheadline in the cover-tinted secondary, then Try again. VoiceOver hears it once as
/// a status when it appears.
struct LoadFailedNotice: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let retry: () -> Void

    var body: some View {
        let text = "Couldn’t reach \(app.serverHost)."
        VStack(alignment: .leading, spacing: 14) {
            Text(text).font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary)
                .fixedSize(horizontal: false, vertical: true)
            // The pill sits 14pt under the text and 16pt over the rows; its 44pt touch area stays.
            PillButton(title: "Try again", action: retry).padding(.vertical, -6)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
        .onAppear { UIAccessibility.post(notification: .announcement, argument: text) }
    }
}

struct PageError: View {
    @Environment(Accent.self) private var accent
    let message: String
    let retry: () -> Void
    var body: some View {
        VStack(alignment: .leading, spacing: 14) {
            Text(message).font(.subheadline).lineSpacing(2).foregroundStyle(accent.secondary)
                .fixedSize(horizontal: false, vertical: true)
            PillButton(title: "Try again", action: retry)
        }
        .frame(maxWidth: .infinity, alignment: .leading)
        .accessibilityElement(children: .contain)
    }
}

/// The art as the panel covers it: darkened in dark mode (brightness .15), faded into the
/// ground in light mode (opacity .25).
struct ArtCover: View {
    @Environment(\.colorScheme) private var scheme
    let progress: CGFloat
    var body: some View {
        Group {
            if scheme == .light {
                ZStack { Color.black.opacity(0.1 * min(1, progress * 4)); Theme.ground.opacity(min(0.75, progress)) }
            } else {
                Color.black.opacity(min(0.85, progress))
            }
        }
        .allowsHitTesting(false)
    }
}
