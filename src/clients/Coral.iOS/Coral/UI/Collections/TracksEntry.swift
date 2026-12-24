import SwiftUI

/// Task 467's design options: how the Tracks page is reached. The user picks one; the build keeps that one and deletes
/// this enum and the others. `-tracksEntry <name>` picks one at launch for the screenshots.
enum TracksEntry: String {
    /// A small Tracks pill in Home's top bar, beside the account button.
    case home
    /// An Albums and Tracks switch at the top of the Albums tab.
    case albums
    /// The Playlists tab's Tracks row, first in the list, with its own Shuffle button.
    case playlists

    static let key = "tracksEntry"
}

/// Home's way to the Tracks page: a pill in the top bar. It hides while the library is empty, and offline with
/// nothing downloaded (the Tracks page would be empty).
struct TracksPill: View {
    @Environment(AppModel.self) private var app
    @AppStorage(TracksEntry.key) private var entry = TracksEntry.home

    var body: some View {
        if entry == .home, !app.catalog.albums.isEmpty, !app.reachability.offline || !app.downloads.localTracks.isEmpty {
            PillButton(title: "Tracks", image: "music-notes") { app.nav.path.append(Route.tracks) }
                .accessibilityIdentifier("home-tracks")
        }
    }
}

/// The Albums tab's two lists (option B).
enum AlbumsList: String {
    case albums, tracks

    static let key = "albumsList"
}

/// The Albums tab with its switch: the albums, or every track (option B). With no albums there is no switch.
struct AlbumsAndTracks: View {
    @Environment(AppModel.self) private var app
    @AppStorage(TracksEntry.key) private var entry = TracksEntry.home
    @AppStorage(AlbumsList.key) private var list = AlbumsList.albums

    var body: some View {
        if entry == .albums, !app.catalog.albums.isEmpty {
            VStack(alignment: .leading, spacing: 0) {
                PageSegments(selection: $list, options: [(.albums, "Albums"), (.tracks, "Tracks")])
                if list == .tracks {
                    TracksContent()
                } else {
                    AlbumsPage().padding(.top, 16)
                }
            }
        } else {
            AlbumsPage()
        }
    }
}

/// The Albums tab's bar buttons: the albums' sort and layout, or the tracks' sort (option B).
struct AlbumsTabControls: View {
    @AppStorage(TracksEntry.key) private var entry = TracksEntry.home
    @AppStorage(AlbumsList.key) private var list = AlbumsList.albums

    var body: some View {
        if entry == .albums, list == .tracks { TracksSortButton() } else { AlbumsControls() }
    }
}
