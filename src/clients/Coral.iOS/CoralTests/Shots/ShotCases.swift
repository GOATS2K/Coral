import SwiftUI
@testable import Coral

/// The views `ViewShots` can shoot, by name. Fake data only. To shoot a new view or design case, add it here.
/// Each case is shot in light and dark, so a case should not set its own colour scheme.
enum ShotCases {
    struct Case {
        private(set) var name: String
        let view: @MainActor () -> AnyView
        /// Shot with the largest text.
        private(set) var largest = false
        init(_ name: String, _ view: @escaping @MainActor @Sendable () -> some View) {
            self.name = name
            self.view = { AnyView(view()) }
        }
        var atLargest: Case { var c = self; c.name += "-largest"; c.largest = true; return c }
    }

    /// Every case, and `<name>-largest` for the ones whose layout changes with the largest text.
    @MainActor static let all: [Case] = {
        let boards = LargeTextDesign.Board.Screen.allCases.map { s in Case(s.rawValue) { LargeTextDesign.Board(screen: s) } }
        let others: Set = ["track-details", "track-details-estimated", "mini-player-playing", "up-next-after", "artists-a-z", "tracks-title", "playlist-page",
                           "downloads-page", "tracks-filters", "tracks-from-track", "mix-choices", "mix-key", "mix-bpm", "mix-start-found"]
        return cases + boards + (boards + cases.filter { others.contains($0.name) }).map(\.atLargest)
    }()

    @MainActor private static let cases: [Case] = [
        Case("track-details") { sheet(TrackDetailsSheet(track: TrackDetailsDesign.full, artwork: nil)) },
        Case("track-details-estimated") { sheet(TrackDetailsSheet(track: TrackDetailsDesign.estimated, artwork: nil)) },
        Case("track-details-nothing") { sheet(TrackDetailsSheet(track: TrackDetailsDesign.bare, artwork: nil)) },
        Case("track-details-file-admin") { file(TrackDetailsDesign.admin) },
        Case("track-details-file-user") { file(TrackDetailsDesign.user) },
        Case("track-details-file-long-name") { file(TrackDetailsDesign.longName, of: TrackDetailsDesign.aac) },
        Case("track-details-file-offline") { file(nil) },
        Case("track-details-file-large-text") { file(TrackDetailsDesign.longName, of: TrackDetailsDesign.aac, size: .accessibility5) },
        Case("track-details-file-large-text-no-spaces") { file(TrackDetailsDesign.noSpaces, size: .accessibility5) },
        Case("wash") { WashDesign.Board() },
        Case("now-playing") { TrackDetailsDesign.NowPlayingDesign(track: TrackDetailsDesign.full) },
        Case("seek-bar-light-cover") { SeekBarDesign.Board(.light) },
        Case("seek-bar-dark-cover") { SeekBarDesign.Board(.dark) },
        Case("seek-bar-today-light-cover") { SeekBarDesign.Board(.light, loads: false) },
        Case("seek-bar-today-dark-cover") { SeekBarDesign.Board(.dark, loads: false) },
        Case("up-next-before") { UpNextDesign.Board(c: .before) },
        Case("up-next-after") { UpNextDesign.Board(c: .after) },
        Case("up-next-last") { UpNextDesign.Board(c: .last) },
        Case("up-next-repeat-all") { UpNextDesign.Board(c: .repeatAll) },
        Case("up-next-repeat-one") { UpNextDesign.Board(c: .repeatOne) },
        Case("download-progress") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[0]) },
        Case("download-progress-waiting") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[1]) },
        Case("download-progress-last-track") { DownloadProgressDesign.Board(c: DownloadProgressDesign.cases[2]) },
        Case("sign-in-empty") { SignInView(server: "") },
        Case("sign-in-local") { SignInView(server: "http://192.168.1.20:5031", local: true) },
        Case("sign-in-local-password") { SignInView(server: "http://192.168.1.20:5031", local: true, withPassword: true) },
        Case("sign-in-local-large-text") {
            SignInView(server: "http://192.168.1.20:5031", local: true).dynamicTypeSize(.accessibility3)
        },
        Case("sign-in-local-refused") {
            SignInView(server: "http://192.168.1.20:5031",
                       error: .init(field: .password, message: "Enter your username and password"))
        },
        Case("download-progress-queue") { DownloadProgressDesign.QueueBoard() },
        Case("lighting-hidden-tab") { LightingDesign.Board() },
        Case("downloads-page") { DownloadProgressDesign.PageBoard() },
        Case("sign-out-asks") { AboutPreview(server: "0.2.0 · 4e4eeea · 16 Dec 2026", asking: 158_000_000) },
        Case("live-card") { DownloadCardDesign.Card() },
        Case("live-card-stale") { DownloadCardDesign.Card(stale: true) },
        Case("live-island-row") { DownloadCardDesign.IslandRow() },
        Case("live-island-row-stale") { DownloadCardDesign.IslandRow(stale: true) },
        Case("mini-player-playing") { MiniPlayerDesign.Board(c: .playing) },
        Case("mini-player-paused") { MiniPlayerDesign.Board(c: .paused) },
        Case("mini-player-loading") { MiniPlayerDesign.Board(c: .loading) },
        Case("mini-player-failed") { MiniPlayerDesign.Board(c: .failed) },
        Case("dot-grid") { ZStack { Theme.ground; DotGrid(phase: 0) }.ignoresSafeArea() },
        Case("dot-grid-out") { ZStack { Theme.ground; DotGrid(phase: 1) }.ignoresSafeArea() },
        Case("dot-grid-reduce-motion") { ZStack { Theme.ground; DotGrid(reduceMotion: true) }.ignoresSafeArea() },
        Case("artists-a-z") { ArtistsDesign.Board(c: .aToZ) },
        Case("artists-z-a") { ArtistsDesign.Board(c: .zToA) },
        Case("artists-downloaded") { ArtistsDesign.Board(c: .downloaded) },
        Case("artists-nothing-downloaded") { ArtistsDesign.Board(c: .nothingDownloaded) },
        Case("tracks-title") { LibraryListsDesign.Board(c: .tracksTitle) },
        Case("tracks-artist") { LibraryListsDesign.Board(c: .tracksArtist) },
        Case("tracks-modified") { LibraryListsDesign.Board(c: .tracksModified) },
        Case("tracks-find") { LibraryListsDesign.Board(c: .tracksFind) },
        Case("tracks-find-none") { LibraryListsDesign.Board(c: .tracksNone) },
        Case("tracks-filters") { MixFilterDesign.Board(c: .chips) },
        Case("tracks-key-chosen") { MixFilterDesign.Board(c: .keyChosen) },
        Case("tracks-key-chosen-traditional") { MixFilterDesign.Board(c: .keyChosen, notation: .traditional) },
        Case("tracks-from-track") { MixFilterDesign.Board(c: .seed) },
        Case("tracks-from-track-traditional") { MixFilterDesign.Board(c: .seed, notation: .traditional) },
        Case("tracks-from-track-no-key") { MixFilterDesign.Board(c: .seedNoKey) },
        Case("tracks-no-match") { MixFilterDesign.Board(c: .none) },
        Case("mix-choices") { MixFilterDesign.Board(c: .choices) },
        Case("mix-choices-traditional") { MixFilterDesign.Board(c: .choices, notation: .traditional) },
        Case("mix-key") { MixFilterDesign.Board(c: .key) },
        Case("mix-key-traditional") { MixFilterDesign.Board(c: .key, notation: .traditional) },
        Case("mix-bpm") { MixFilterDesign.Board(c: .bpm) },
        Case("mix-start") { MixFilterDesign.Board(c: .start) },
        Case("mix-start-found") { MixFilterDesign.Board(c: .startFound) },
        Case("mix-start-none") { MixFilterDesign.Board(c: .startNone) },
        Case("appearance-keys") { NavigationStack { AppearancePage() }.defaultScrollAnchor(.bottom) },
        Case("albums-title") { LibraryListsDesign.Board(c: .albumsTitle) },
        Case("albums-played") { LibraryListsDesign.Board(c: .albumsPlayed) },
        Case("library") { LibraryDesign.Board() },
        Case("library-largest") { LibraryDesign.Board().dynamicTypeSize(.accessibility5) },
        Case("library-older-server") { LibraryDesign.Board(olderServer: true) },
        Case("library-mixes") { LibraryDesign.Board(.mixes) },
        Case("library-mixes-none") { LibraryDesign.Board(.mixes, mixes: []) },
        Case("library-mixes-largest") { LibraryDesign.Board(.mixes).dynamicTypeSize(.accessibility5) },
        Case("library-labels") { LibraryDesign.Board(.labels) },
        Case("library-label") { LibraryDesign.Board(LibraryDesign.label) },
        Case("library-label-largest") { LibraryDesign.Board(LibraryDesign.label).dynamicTypeSize(.accessibility5) },
        Case("library-genres") { LibraryDesign.Board(.genres) },
        Case("library-genre") { LibraryDesign.Board(.group(.genre("Dubstep"), "Dubstep")) },
        Case("library-years") { LibraryDesign.Board(.years) },
        Case("library-downloads-none") { LibraryDesign.Board(.downloaded) },
        Case("home-favourites") { LibraryListsDesign.Board(c: .homeFavourites) },
        Case("playlist-page") { LibraryListsDesign.Board(c: .playlist) },
        Case("music-folders-scan") { MusicFoldersDesign.Board() },
        Case("analysis-home") { AnalysisNoticeDesign.Board(c: .homeTime) },
        Case("analysis-home-count") { AnalysisNoticeDesign.Board(c: .homeCount) },
        Case("analysis-settings") { AnalysisNoticeDesign.Board(c: .settings) },
        Case("empty-home") { EmptyLibraryDesign.Board() },
        Case("empty-home-user") { EmptyLibraryDesign.Board(role: .user) },
        Case("empty-home-scan") { EmptyLibraryDesign.Board(scan: .reading(done: 3_240, total: 8_300)) },
        Case("empty-albums") { EmptyLibraryDesign.Board(.albums) },
        Case("empty-artists") { EmptyLibraryDesign.Board(.artists) },
        Case("empty-artists-user") { EmptyLibraryDesign.Board(.artists, role: .user) },
        Case("empty-home-largest") { EmptyLibraryDesign.Board().dynamicTypeSize(.accessibility5) },
        Case("empty-home-user-largest") { EmptyLibraryDesign.Board(role: .user).dynamicTypeSize(.accessibility5) },
        Case("mix-states") { MixDesign.Board() },
        Case("mix-over-an-hour") { MixDesign.Board(tunes: MixDesign.longTunes) },
        Case("mix-over-an-hour-largest") { MixDesign.Board(tunes: MixDesign.longTunes).dynamicTypeSize(.accessibility5) },
        Case("mix-states-largest") { MixDesign.Board().dynamicTypeSize(.accessibility5) },
        Case("mix-offer-one") { MixDesign.Offers(c: .one) },
        Case("mix-offer-two") { MixDesign.Offers(c: .two) },
        Case("mix-offer-searching") { MixDesign.Offers(c: .searching) },
        Case("mix-offer-counting") { MixDesign.Offers(c: .counting) },
        Case("mix-offer-several") { MixDesign.Offers(c: .several) },
        Case("mix-offer-done") { MixDesign.Offers(c: .done) },
        Case("mix-offer-nothing") { MixDesign.Offers(c: .nothing) },
        Case("mix-offer-largest") { MixDesign.Offers(c: .one).dynamicTypeSize(.accessibility5) },
        Case("mix-offer-counting-largest") { MixDesign.Offers(c: .counting).dynamicTypeSize(.accessibility5) },
        Case("mix-matches") { MixDesign.Board(tunes: MixDesign.tunes + [MixDesign.choice]) },
        Case("choose-track") { sheet(ChooseTrackSheet(tune: MixDesign.choice) { _ in }) },
        Case("choose-track-largest") { sheet(ChooseTrackSheet(tune: MixDesign.choice) { _ in }.dynamicTypeSize(.accessibility5)) },
        Case("album-day") { AlbumPageDesign.Board(c: .day) },
        Case("album-month") { AlbumPageDesign.Board(c: .month) },
        Case("album-year") { AlbumPageDesign.Board(c: .year) },
        Case("album-long-genre") { AlbumPageDesign.Board(c: .longGenre) },
        Case("album-large") { AlbumPageDesign.Board(c: .large) },
        Case("album-largest") { AlbumPageDesign.Board(c: .largest) },
    ]

    /// Track details scrolled to its end, with this answer from the server.
    static func file(_ info: Components.Schemas.TrackFileInfoDto?, of track: Track = TrackDetailsDesign.full, size: DynamicTypeSize = .large) -> some View {
        sheet(TrackDetailsSheet(track: track, artwork: nil, info: info).defaultScrollAnchor(.bottom).dynamicTypeSize(size))
    }

    /// Shows `content` as a sheet over the app's ground colour.
    static func sheet(_ content: some View) -> some View {
        Theme.ground.ignoresSafeArea().sheet(isPresented: .constant(true)) { content }
    }
}
