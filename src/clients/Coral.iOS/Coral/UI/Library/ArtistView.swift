import SwiftUI
import UIKit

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
        let offline = app.reachability.offline
        let releases = detail?.releases ?? app.catalog.artistIndex.byId[id]?.albums ?? []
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
                                if let q = app.settings.downloadQuality.query { downloadArtist(q) } else { downloadSheet = true }
                            }
                        }
                        .padding(.top, 17)
                        if offline, releases.isEmpty, others.isEmpty {
                            NotDownloaded(noun: "artist") { reload += 1 }.padding(.top, 20)
                        }
                        if !releases.isEmpty {
                            PageSectionHeader(title: "Releases").padding(.top, 13)
                            ForEach(ReleaseGroup.sorted(releases).prefix(4)) { a in
                                ReleaseRow(album: a, subtitle: ReleaseGroup.kindYear(a), art: 64)
                            }
                            GlassPill(title: "See discography") { app.nav.path.append(.discography(id, name)) }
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
                                PageSectionHeader(title: g.title) { app.nav.path.append(.discography(id, name, filter: g.title)) }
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
        .task(id: "\(reload) \(app.reachability.offline)") {
            guard !app.reachability.offline else { return }
            do { detail = try await app.api?.run { try await $0.artist(path: .init(artistId: requestedId)).ok.body.json }; error = nil } catch { self.error = error.localizedDescription }
            if let d = detail { lighting?.lightPage(app.api?.url(Self.cover(d.releases)?.medium), in: section) }
        }
    }

    /// The newest release with a cover lights the page, and its discography.
    static func cover(_ releases: [Album]) -> Artwork? {
        ReleaseGroup.sorted(releases).first { $0.artworks != nil }?.artworks
    }

    @ViewBuilder private func menu(_ releases: [Album]) -> some View {
        Button { app.nav.path.append(.discography(id, name)) } label: { Label("Discography", systemImage: "square.grid.2x2") }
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
        guard let api = app.api, !releases.isEmpty || app.reachability.offline else { return }
        let ordered = ReleaseGroup.sorted(releases)
        if app.reachability.offline {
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
        // Signed out while they loaded: nothing plays.
        guard !tracks.isEmpty, app.api === api else { return }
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
                    Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 6).frame(width: 44, height: 44)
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
