import SwiftUI

/// Home's way to the Tracks page: a pill in the top bar. It hides while the library is empty, and offline with
/// nothing downloaded (the Tracks page would be empty).
struct TracksPill: View {
    @Environment(AppModel.self) private var app

    var body: some View {
        if !app.catalog.albums.isEmpty, !app.reachability.offline || !app.downloads.localTracks.isEmpty {
            PillButton(title: "Tracks", image: "music-notes") { app.nav.path.append(Route.tracks) }
                .accessibilityIdentifier("home-tracks")
        }
    }
}
