import SwiftUI

/// The album "sleeve": full-bleed art stays put while a glass panel scrolls up over it, and the art dims
/// as it is covered. Playlists use the same object with a mosaic.
struct Sleeve<Art: View, Panel: View>: View {
    @ViewBuilder let art: Art
    @ViewBuilder let panel: Panel
    @State private var dim: CGFloat = 0

    var body: some View {
        GeometryReader { geo in
            let w = geo.size.width
            ZStack(alignment: .topLeading) {
                art.frame(width: w, height: w).clipped()
                    .overlay(Theme.ground.opacity(dim))
                    .ignoresSafeArea(edges: .top)
                ScrollView(showsIndicators: false) {
                    VStack(spacing: 0) {
                        Color.clear.frame(height: w - 28 - geo.safeAreaInsets.top)
                        VStack(alignment: .leading, spacing: 0) { panel }
                            .padding(.horizontal, 24).padding(.top, 22).padding(.bottom, 120)
                            .frame(maxWidth: .infinity, minHeight: geo.size.height + geo.safeAreaInsets.bottom, alignment: .top)
                            .glass(UnevenRoundedRectangle(topLeadingRadius: 28, topTrailingRadius: 28, style: .continuous))
                    }
                }
                .onScrollGeometryChange(for: CGFloat.self) { $0.contentOffset.y + $0.contentInsets.top } action: { _, y in
                    dim = min(0.85, max(0, y / w))
                }
                FloatingBack()
            }
        }
        .background(Theme.ground.opacity(0.001))
        .toolbar(.hidden, for: .navigationBar)
    }
}

/// Title block shared by album and playlist: name, by-line, meta, shuffle and play.
struct SleeveHead: View {
    let title: String
    let by: String
    let meta: String
    var onBy: (() -> Void)? = nil
    let shuffle: () -> Void
    let play: () -> Void

    var body: some View {
        HStack(spacing: 8) {
            VStack(alignment: .leading, spacing: 2) {
                Text(title).font(.system(size: 26, weight: .semibold)).tracking(-0.5).fixedSize(horizontal: false, vertical: true)
                if let onBy {
                    Button(action: onBy) { Text(by).font(.system(size: 16)).foregroundStyle(Theme.dim).multilineTextAlignment(.leading) }.buttonStyle(.plain)
                } else {
                    Text(by).font(.system(size: 16)).foregroundStyle(Theme.dim)
                }
                Text(meta).font(.system(size: 13)).monospacedDigit().foregroundStyle(Theme.dim)
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            IconButton(symbol: "shuffle", size: 18, weight: .medium, label: "Shuffle", action: shuffle)
            CoralButton(symbol: "play.fill", iconSize: 24, label: "Play", action: play)
        }
    }
}

func longDuration(_ seconds: Int) -> String {
    let h = seconds / 3600, m = seconds % 3600 / 60
    return h > 0 ? "\(h) hr \(m) min" : "\(m) min"
}

struct PlaylistView: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    @State private var playlist: Playlist?
    @State private var error: String?

    var body: some View {
        let tracks = (playlist?.tracks ?? []).sorted { $0.position < $1.position }.map(\.track)
        Sleeve {
            Mosaic(artworks: tracks.map { $0.album.artworks ?? app.artwork($0.album.id) })
        } panel: {
            SleeveHead(title: playlist?.name ?? "Favourites", by: "Playlist",
                       meta: "\(plural(tracks.count, "track")) · \(longDuration(tracks.reduce(0) { $0 + $1.durationInSeconds }))",
                       shuffle: { start(tracks, shuffled: true) }, play: { start(tracks) })
            VStack(spacing: 0) {
                ForEach(Array(tracks.enumerated()), id: \.element.id) { i, t in
                    CoverTrackRow(track: t, showDuration: true) { start(tracks, at: i) }
                }
            }
            .padding(.top, 16)
            .overlay(alignment: .top) { Theme.line.frame(height: 1).padding(.top, 16) }
            if playlist == nil, error == nil { ProgressView().tint(Theme.dim).frame(maxWidth: .infinity).padding(.top, 30) }
            if let error { Text(error).font(.system(size: 15)).foregroundStyle(Theme.dim).padding(.top, 20) }
            if playlist != nil, tracks.isEmpty {
                Text("Tracks you favourite in Coral will show up here.").font(.system(size: 15)).foregroundStyle(Theme.dim).padding(.top, 20)
            }
        }
        .task {
            do { playlist = try await app.api?.get("api/favorites/tracks") } catch { self.error = error.localizedDescription }
            accent.lightPage(app.api?.url(tracks.first.flatMap { $0.album.artworks ?? app.artwork($0.album.id) }?.medium))
        }
    }

    private func start(_ tracks: [Track], at i: Int = 0, shuffled: Bool = false) {
        guard !tracks.isEmpty else { return }
        player.shuffle = shuffled
        player.play(tracks: tracks, at: shuffled ? Int.random(in: 0..<tracks.count) : i, from: playlist?.name ?? "Favourites")
        app.nowPlayingOpen = true
    }
}
