#if DEBUG
import SwiftUI

/// Design cases for task 324 (Like and Dislike), on the app signed in to a test server (`scripts/test-server.sh`):
/// launch with `-design-rating <case>` and `CORAL_DESIGN_ALBUM=<album id>`. The tracks and covers are the server's;
/// the queue and the ratings are set here. Cases: `unrated`, `liked`, `disliked` (a More like this pick playing),
/// `album` (an album track, which can't be rated), `list` (More like this with a liked and a disliked row),
/// `failed` (saving failed), `playlist` and `playlist-menu`
/// (the playlist page's More like this), `playlist-open` (the playlist page, nothing rated: RatingUITests).
@MainActor
enum RatingDesign {
    static var launched: String? {
        let a = CommandLine.arguments
        guard let i = a.firstIndex(of: "-design-rating"), i + 1 < a.count else { return nil }
        return a[i + 1]
    }

    /// Now playing opens scrolled to More like this.
    static var scrollsToSimilar: Bool { ["list", "menu", "failed"].contains(launched ?? "") }

    /// `playlist`: the playlist page (CORAL_DESIGN_PLAYLIST) with its first More like this row liked and its third
    /// disliked.
    static func ratePlaylistRecs(_ recs: [Track], playlist id: String, app: AppModel) {
        guard launched == "playlist" || launched == "playlist-menu", recs.count > 2 else { return }
        app.ratings.setForDesign(.up, trackId: recs[0].id, .playlist(id))
        app.ratings.setForDesign(.down, trackId: recs[2].id, .playlist(id))
    }

    static func apply(app: AppModel, player: Player) async {
        guard let c = launched, let api = app.api else { return }
        for _ in 0..<100 where app.catalog.albums.isEmpty { try? await Task.sleep(for: .milliseconds(100)) }
        if c.hasPrefix("playlist"), let id = ProcessInfo.processInfo.environment["CORAL_DESIGN_PLAYLIST"] {
            try? await Task.sleep(for: .seconds(1))
            app.nav.tab = .playlists
            app.nav.stacks[.playlists]!.routes = [.userPlaylist(id)]
            return
        }
        for _ in 0..<100 where app.catalog.albums.isEmpty { try? await Task.sleep(for: .milliseconds(100)) }
        guard let albumId = ProcessInfo.processInfo.environment["CORAL_DESIGN_ALBUM"] ?? app.catalog.albums.first?.id,
              let d = try? await api.run({ try await $0.album(path: .init(albumId: albumId)).ok.body.json }) else { return }
        let seed = Track.albumOrder(d.tracks)[0]
        let recs = (try? await api.run { try await $0.recommendationsForTrack(path: .init(trackId: seed.id)).ok.body.json }) ?? []
        guard let pick = Track.moreLikeThis(recs, for: seed).first else { return }
        let first = QueueItem(track: seed, artwork: app.catalog.artwork(seed.album.id))
        let picked = QueueItem(track: pick, artwork: app.catalog.artwork(pick.album.id), auto: true, seedTrackId: seed.id, picked: true)
        let items = c == "album" ? [first] : [first, picked]
        let pickContext = RateContext.track(seed.id, .moreLikeThis)
        player.mirror(.init(items: items, index: items.count - 1, playing: true, position: 74, shuffle: false, unshuffled: [],
                            repeatMode: .off, autoplay: true, context: .album(albumId), source: d.name))
        switch c {
        case "liked": app.ratings.setForDesign(.up, trackId: pick.id, pickContext)
        case "disliked": app.ratings.setForDesign(.down, trackId: pick.id, pickContext)
        default: break
        }
        app.nav.nowPlayingOpen = true
        guard ["list", "menu", "failed"].contains(c) else { return }
        for _ in 0..<100 where !player.recommendationsLoaded { try? await Task.sleep(for: .milliseconds(100)) }
        let shown = Array(player.shownRecommendations)
        guard shown.count > 3 else { return }
        if c != "failed" {
            for (t, r) in [(shown[1], Rating.up), (shown[3], .down)] {
                if let ctx = player.rateContext(forRecommendation: t) { app.ratings.setForDesign(r, trackId: t.id, ctx) }
            }
        }
        try? await Task.sleep(for: .seconds(1))
        if c == "failed" {
            app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(pick.album.id), text: "Can’t save your rating. Try again.", whole: true)
        }
    }
}
#endif
