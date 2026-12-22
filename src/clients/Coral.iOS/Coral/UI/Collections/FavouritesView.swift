import SwiftUI

// MARK: Favourites

struct FavouritesView: View {
    @Environment(\.tabSection) private var section
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    enum Segment: Hashable { case tracks, albums, artists }
    @State private var segment = Segment.tracks
    @State private var tracks: [Track]?
    @State private var albums: [Album]?
    @State private var artists: [ArtistListItem]?
    @State private var error: String?

    var body: some View {
        CollectionPage(route: .playlist, title: "Favourites") {
            PageSegments(selection: $segment, options: [(.tracks, "Tracks"), (.albums, "Albums"), (.artists, "Artists")])
                .padding(.top, 14)
            switch segment {
            case .tracks:
                let list = tracks ?? []
                if !list.isEmpty {
                    PlayShuffle(name: "Favourites", play: { startPlaying(player, list, from: "Favourites", context: .favourites) },
                                shuffle: { startPlaying(player, list, shuffled: true, from: "Favourites", context: .favourites) }, fill: true)
                        .padding(.top, 14).padding(.bottom, 4)
                }
                LazyVStack(spacing: 0) {
                    ForEach(Array(list.enumerated()), id: \.element.id) { i, t in
                        LibraryTrackRow(track: t) { startPlaying(player, list, at: i, from: "Favourites", context: .favourites) }
                    }
                }
                status(loaded: tracks != nil, empty: list.isEmpty, hint: "No favourite tracks yet. Tap ♡ on Now playing or in any track’s ··· menu.")
            case .albums:
                let list = albums ?? []
                LazyVGrid(columns: [GridItem(.flexible(), spacing: 16), GridItem(.flexible(), spacing: 16)], spacing: 20) {
                    ForEach(list) { a in AlbumCard(album: a, tinted: true) }
                }
                .padding(.top, 18)
                status(loaded: albums != nil, empty: list.isEmpty, hint: "No favourite albums yet. Tap ♡ on any album.")
            case .artists:
                let list = artists ?? []
                LazyVStack(spacing: 0) {
                    ForEach(list, id: \.id) { a in FavouriteArtistRow(id: a.id, name: a.name, count: plural(Int(a.releaseCount), "release"), artwork: a.artwork) }
                }
                .padding(.top, 8)
                status(loaded: artists != nil, empty: list.isEmpty, hint: "No favourite artists yet. Tap ♡ on any artist.")
            }
        }
        .onAppear { lighting?.lightPage(app.api?.url(tracks?.first.flatMap { app.catalog.artwork($0.album.id) }?.medium), in: section) }
        .task { await load() }
        // A heart changed elsewhere: follow it.
        .onChange(of: app.favourites.version) { Task { await load() } }
    }

    @ViewBuilder private func status(loaded: Bool, empty: Bool, hint: String) -> some View {
        if let error, !loaded {
            PageError(message: error) { self.error = nil; Task { await load() } }.padding(.top, 20)
        } else if !loaded {
            Spinner(ring: Theme.track, head: accent.secondary).frame(maxWidth: .infinity).padding(.top, 30)
        } else if empty {
            Text(hint).font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 20)
        }
    }

    private func load() async {
        guard let api = app.api else { return }
        // Task 105: the three lists get the first-load limit together (4 s), then the page error. One limit for the
        // page, so one slow moment doesn't count three times toward offline.
        do {
            let all = try await withTimeout(CoralAPI.firstLoadTimeout) {
                // Not reported one by one: the page counts its failure once, below.
                async let t = api.run(report: false) { try await $0.favoriteTracks().ok.body.json }
                async let al = api.run(report: false) { try await $0.favoriteAlbums().ok.body.json }
                async let ar = api.run(report: false) { try await $0.favoriteArtists().ok.body.json }
                return try await FavouriteLists(tracks: t.orderedTracks, albums: al, artists: ar)
            }
            tracks = all.tracks
            albums = all.albums
            artists = all.artists.sorted { $0.name.localizedStandardCompare($1.name) == .orderedAscending }
        } catch {
            guard !Task.isCancelled else { return }
            // A network failure or the shared limit running out counts once toward offline, however many calls failed.
            if (error as? APIError)?.isNetwork == true { app.reachability.requestFailed() }
            self.error = error.localizedDescription
        }
        lighting?.lightPage(app.api?.url(tracks?.first.flatMap { app.catalog.artwork($0.album.id) }?.medium), in: section)
    }
}

/// Favourites' artist row: 48pt round picture, name, release count, chevron.
private struct FavouriteArtistRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    let id: String
    let name: String
    /// The server's release count, which comes with the favourite.
    let count: String
    /// The favourite's own artwork, so the picture doesn't wait for the artist list.
    let artwork: Artwork?
    var body: some View {
        Button { app.nav.path.append(Route.artist(id, name)) } label: {
            HStack(spacing: 12) {
                Cover(url: app.api?.url((artwork ?? app.catalog.artistCover(id))?.small), circle: true).frame(width: 48, height: 48)
                VStack(alignment: .leading, spacing: 0) {
                    Text(name).font(.body).lineLimit(1)
                    Text(count).font(.subheadline).foregroundStyle(accent.secondary)
                }
                Spacer(minLength: 8)
                Chevron()
            }
            .padding(.vertical, 6).frame(minHeight: 64).contentShape(Rectangle())
            .overlay(alignment: .bottom) { Hairline() }
        }
        .buttonStyle(RowStyle())
        .accessibilityLabel("\(name), \(count)")
    }
}
