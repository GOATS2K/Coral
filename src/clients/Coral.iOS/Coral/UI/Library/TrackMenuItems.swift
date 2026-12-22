import SwiftUI
import UIKit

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
            app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: "Playing next", undo: id)
        } label: { Label("Play next", systemImage: "text.line.first.and.arrowtriangle.forward") }
        Button {
            let id = player.enqueue(track)
            app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: "Added to queue", undo: id)
        } label: { Label("Add to queue", systemImage: "text.line.last.and.arrowtriangle.forward") }
        // After Add to queue. Offline a tap says why. It is not greyed: a
        // system menu only dims a disabled item, which takes no tap (checked on the simulator, task 148).
        Button { startRadio() } label: { Label("Start radio", systemImage: "dot.radiowaves.left.and.right") }
        Button { app.nav.nowPlayingOpen = false; app.nav.addToPlaylist = track } label: { Label("Add to playlist", systemImage: "text.badge.plus") }
        if app.downloads.local(track.id) == nil {
            Button {
                if app.explainOfflineDownload() { return }
                // New downloads = Ask: choose the quality, as for albums and artists.
                if let q = app.settings.downloadQuality.query {
                    app.downloads.download(track: track, artwork: app.catalog.artwork(track.album.id), quality: q)
                } else { app.nav.nowPlayingOpen = false; app.nav.downloadTrack = track }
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
            Button { app.nav.nowPlayingOpen = false; app.nav.path.append(.album(track.album.id)) } label: {
                // The album glyph: the Albums tab's icon.
                Label { Text("Go to album") } icon: { Image("menu-albums") }
            }
        }
        let credited = track.artists.filter { $0.name != variousArtists }
        let artists = credited.filter(\.isMain).isEmpty ? credited : credited.filter(\.isMain)
        if artists.count == 1, let a = artists.first {
            Button { go(a.id, a.name) } label: { Label("Go to artist", systemImage: "person") }
        } else if artists.count > 1 {
            // Several artists open a submenu (the system draws its trailing chevron).
            Menu {
                ForEach(artists, id: \.id) { a in Button(a.name) { go(a.id, a.name) } }
            } label: { Label("Go to artist", systemImage: "person") }
        }
        // Track details: key, BPM and mood, in its own group before Don't recommend (as on web).
        Divider()
        Button { app.nav.trackDetails = track } label: { Label("Track details", systemImage: "pianokeys") }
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

    private func go(_ id: String, _ name: String) { app.nav.nowPlayingOpen = false; app.nav.path.append(.artist(id, name)) }

    /// Replaces the queue with the track's radio. If it can't start, the queue stays and a notice says why;
    /// offline there is no request.
    private func startRadio() {
        if app.reachability.offline {
            app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can start a radio when you’re back online.")
            return
        }
        let (app, player, track) = (app, player, track)
        Task {
            do { try await player.startRadio(track) } catch {
                Log.ui.error("Start radio for \(track.title, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
                let none = if case APIError.notFound = error { true } else { false }
                app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: none ? "No similar tracks yet" : "Can’t start radio. Try again.")
            }
        }
    }


}
