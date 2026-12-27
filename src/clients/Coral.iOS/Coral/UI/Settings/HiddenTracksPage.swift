import SwiftUI

// MARK: Hidden from recommendations

/// The tracks hidden from recommendations, newest first, each with Recommend again. Empty says how to hide one;
/// a failed load offers Try again. Offline the list stays as last loaded and the pills are greyed, still tappable.
struct HiddenTracksPage: View {
    @Environment(AppModel.self) private var app
    @State private var items: [ExcludedTrack]?
    @State private var failed = false

    init(items: [ExcludedTrack]? = nil) { _items = State(initialValue: items) }

    var body: some View {
        // A title this long reads inline (as iOS Settings' long titles do) rather than cut off as a large title.
        SettingsPage(largeTitle: false) {
            if let items {
                Text(items.isEmpty ? "To hide a track, open its menu and choose “Don’t recommend this track”."
                     : "These tracks don’t appear in More like this, radio or playlist suggestions.")
                    .font(.subheadline).foregroundStyle(SettingsColor.value)
                    .fixedSize(horizontal: false, vertical: true)
                    .padding(.horizontal, 16)
                if !items.isEmpty {
                    SettingsCard {
                        ForEach(items, id: \.track.id) { e in
                            HiddenTrackRow(entry: e, last: e.track.id == items.last?.track.id)
                        }
                    }
                }
            } else if failed {
                PageError(message: "Couldn’t load your hidden tracks.") { failed = false; Task { await load() } }
                    .padding(.horizontal, 16)
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 40)
            }
        }
        .navigationTitle("Hidden from recommendations")
        .plainBack("Settings")
        .task(id: app.recommendations.version) { await load() }
    }

    /// Offline or on an error, a list already shown stays as it was.
    private func load() async {
        guard let api = app.api else { return }
        do {
            let list = try await api.run { try await $0.excludedTracks().ok.body.json }
            guard app.api === api else { return }
            items = list
            app.recommendations.sync(Set(list.map(\.track.id)))
            failed = false
        } catch {
            Log.ui.error("hidden tracks: \(error.localizedDescription, privacy: .public)")
            if items == nil { failed = true }
        }
    }
}

/// 64pt row: the 40pt cover, the title, the artists only (as album and playlist track rows), and Recommend again.
private struct HiddenTrackRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(\.dynamicTypeSize) private var typeSize
    let entry: ExcludedTrack
    var last = false

    var body: some View {
        let t = entry.track
        VStack(spacing: 0) {
            LargeTextStack(spacing: 12) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url((entry.artworks ?? app.catalog.artwork(t.album.id))?.small), radius: 6).frame(width: 40, height: 40)
                    VStack(alignment: .leading, spacing: 0) {
                        Text(t.title).font(.body).lineLimit(1)
                        Text(t.artistLine).font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                    }
                    .frame(maxWidth: .infinity, alignment: .leading)
                    .accessibilityElement(children: .combine)
                }
                PillButton(title: "Recommend again") { app.recommendations.recommendAgain(t, player: player) }
                    .fixedSize(horizontal: !typeSize.isAccessibilitySize, vertical: true)
                    .opacity(app.reachability.offline ? 0.4 : 1)
                    .accessibilityLabel("Recommend \(t.title) again")
            }
            .padding(.leading, 16).padding(.trailing, 12).padding(.vertical, 6).frame(minHeight: 64)
            if !last { SettingsSeparator(inset: 68) }
        }
    }
}
