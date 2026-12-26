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

    /// Play next, Add to queue, Start radio, Add to playlist, Download, Add to favourites, then the
    /// album and artists, then Track details and Mixes, then Don't recommend this track.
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
        Button { app.startRadio(track, player: player) } label: { Label("Start radio", systemImage: "dot.radiowaves.left.and.right") }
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
        if player.mix.mixes[track.id] != nil, app.nav.path.last != .mix(track.id) || app.nav.nowPlayingOpen {
            Button { app.nav.nowPlayingOpen = false; app.nav.path.append(.mix(track.id)) } label: { Label("Go to tracklist", systemImage: "waveform") }
        }
        if player.mix.mixes[track.id] == nil, track.durationInSeconds > 15 * 60 {
            Button {} label: { Label("Make a tracklist", systemImage: "waveform") }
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
        Button { app.nav.trackDetails = track } label: { Label("Track details", systemImage: "pianokeys") }
        if let on = app.mixes.has(track) {
            Button { if on { app.mixes.remove([track.id]) } else { app.mixes.add(track) } } label: {
                Label(on ? "Remove from Mixes" : "Add to Mixes", systemImage: on ? "minus.circle" : "plus.circle")
            }
        }
        // Don't recommend / Recommend again: the last group. Offline the tap says why nothing changes. A system
        // menu draws no greyed item that still taps (opacity is ignored; only .disabled dims), so it looks as online.
        Divider()
        let hidden = app.recommendations.isHidden(track.id)
        Button {
            if hidden { app.recommendations.recommendAgain(track, player: player) } else { app.recommendations.hide(track, player: player) }
        } label: {
            Label(hidden ? "Recommend this track again" : "Don’t recommend this track", systemImage: hidden ? "sparkles" : "circle.slash")
        }
    }

    private func go(_ id: String, _ name: String) { app.nav.nowPlayingOpen = false; app.nav.path.append(.artist(id, name)) }



}
