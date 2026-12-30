#if DEBUG
import SwiftUI

/// The sheets, menus and rows that change at the accessibility text sizes, with fake data. ShotCases shoots each one at
/// the default size and at the largest.
enum LargeTextDesign {
    /// `credited` artists after the first: more rows in More options.
    static func track(codec: String, credited: Int = 0) -> Track {
        let names = ["Villem", "McLeod", "Lenzman", "DRS"].prefix(credited)
        return Track(id: "large-\(codec)", title: "Lost Friends", durationInSeconds: 225, trackNumber: 1, discNumber: 1, sortIndex: 0,
                     album: .init(id: "a1", name: "Sublimation (Deluxe Edition)"),
                     artists: [.init(id: "r0", name: "Riya", favorited: false, role: .main)] + names.map { .init(id: $0, name: $0, favorited: false, role: .guest) },
                     genres: [], favorited: false, format: .init(codec: codec, sampleRate: 44100, bitrate: codec == "flac" ? 1000 : 320))
    }

    struct Board: View {
        enum Screen: String, CaseIterable {
            case downloadTrack = "download-track", downloadLossless = "download-lossless", downloadArtist = "download-artist"
            case playOn = "play-on", playOnDevices = "play-on-devices", moreOptions = "more-options", sortMenu = "sort-menu", queue = "queue"
            case header = "account-circle", settings = "settings", hidden = "hidden-tracks", playback = "playback"
            case offline = "offline-card", search = "search-scopes", newPlaylist = "new-playlist", addToPlaylist = "add-to-playlist", addFolder = "add-folder"
            case addMusic = "add-music", pageBar = "page-bar", wentOffline = "went-offline", stoppedPlaying = "stopped-playing", serverGone = "server-gone", newPlaylistTrack = "new-playlist-track"
            case notDownloaded = "not-downloaded"
        }
        let screen: Screen
        @State private var app = AppModel(store: nil)
        @State private var player: Player
        @State private var remote: RemoteControl

        init(screen: Screen) {
            self.screen = screen
            let player = Player()
            _player = State(initialValue: player)
            _remote = State(initialValue: RemoteControl(player: player))
        }

        var body: some View {
            ZStack { Theme.ground.ignoresSafeArea(); content }
                .foregroundStyle(Theme.fg)
                .environment(app).environment(player).environment(remote)
                .onAppear {
                    app.design(role: .admin); app.design(username: "kiruna"); app.nav.offlineInfo = true
                    let track = LargeTextDesign.track(codec: "flac", credited: 4)
                    player.mirror(.init(items: [QueueItem(track: track, artwork: nil)] + UpNextDesign.queue, index: 0, playing: true, position: 20,
                                        shuffle: false, unshuffled: [], repeatMode: .off, autoplay: false, context: nil, source: "Design"))
                    player.remote = { _ in }
                    if screen == .wentOffline {
                        remote.banner = RemoteBanner(kind: .Desktop, title: "Living room computer went offline", detail: "Continue here from where it stopped.",
                                                     action: .playHere, sticky: true)
                    }
                    if screen == .stoppedPlaying {
                        remote.banner = RemoteBanner(kind: .Desktop, title: "Living room computer stopped playing", action: .resume, sticky: true)
                    }
                    if screen == .serverGone { remote.banner = RemoteBanner(kind: .Desktop, title: "Can’t reach your Coral server", sticky: true, serverGone: true) }
                    if screen == .playOnDevices {
                        remote.devices = ["Studio Mac", "Living room computer", "Firefox on Linux", "Kitchen iPad", "Office"].map {
                            PlaybackDevice(id: $0, name: $0, kind: .Desktop, isOnline: true, isActive: false, canPlay: true, supportsVolume: false, lastActiveAt: nil)
                        }
                    }
                }
        }

        @ViewBuilder private var content: some View {
            switch screen {
            case .downloadTrack: sheet { DownloadSheet(title: "Lost Friends", tracks: [track(codec: "mp3")]) { _ in } }
            case .downloadLossless: sheet { DownloadSheet(title: "Sublimation (Deluxe Edition)", tracks: [track(codec: "flac")]) { _ in } }
            case .downloadArtist: sheet { DownloadSheet(title: "A Tribe Called Quest", tracks: nil) { _ in } }
            case .playOn, .playOnDevices: sheet { PlayOnSheet() }
            case .newPlaylistTrack: sheet { NewPlaylistSheet(seed: track(codec: "flac")) }
            case .notDownloaded: NotDownloaded(noun: "album") {}.padding(16)
            case .wentOffline, .stoppedPlaying, .serverGone: RemoteBannerView()
            case .newPlaylist: sheet { NewPlaylistSheet(seed: nil) }
            case .addToPlaylist: sheet { AddToPlaylistSheet(track: track(codec: "flac")) }
            case .addFolder: sheet { AddFolderSheet(path: .constant(""), error: nil) { _ in true } }
            case .addMusic: sheet { AddMusicSheet(playlistId: "p1", name: "Late night") }
            case .pageBar:
                // A playlist's bar once its title is under it: + and ···.
                PageBar(back: "Playlists", title: "Late night drum and bass", frosted: true) {
                    ForEach(["plus", "ellipsis"], id: \.self) { Image(systemName: $0).font(.system(size: 19, weight: .medium)).frame(width: 44, height: 44) }
                }
                .frame(maxHeight: .infinity, alignment: .top)
            case .moreOptions: MoreOptionsMenu(open: .constant(true)) {}
            case .sortMenu:
                SortMenu(title: "Sort and filter albums", options: AlbumSort.allCases.map { ($0, $0.label) }, selection: .constant(.added),
                         isPresented: .constant(true), downloadedOnly: .constant(true))
            case .queue: QueueView(compact: .constant(false)) {}
            case .header: HubView(section: .playlists)
            case .settings: SettingsSheet()
            case .hidden: NavigationStack { HiddenTracksPage(items: [hidden]) }
            case .playback: NavigationStack { PlaybackPage() }
            case .offline: OfflineInfo()
            case .search: SearchScopes(filter: .constant(.all), downloadedOnly: .constant(false)).padding(16)
            }
        }

        private func sheet(@ViewBuilder _ content: @escaping () -> some View) -> some View {
            Color.clear.sheet(isPresented: .constant(true)) { content().environment(app).environment(remote) }
        }

        private var hidden: ExcludedTrack {
            .init(track: .init(id: "h1", title: "Lost Friends", durationInSeconds: 225, trackNumber: 1, discNumber: 1, sortIndex: 0,
                               album: .init(id: "a1", name: "Sublimation"), artists: [.init(id: "r0", name: "Riya", favorited: false, role: .main)],
                               genres: [], favorited: false, format: .init(sampleRate: 44100, bitrate: 1000)), excludedAt: .now)
        }
    }
}
#endif
