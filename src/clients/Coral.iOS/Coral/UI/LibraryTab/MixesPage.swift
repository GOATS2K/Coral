import SwiftUI

/// Long tracks: DJ mixes, live sets, radio shows.
struct MixesPage: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    var body: some View {
        let mixes = app.mixes.list
        LibraryShell(route: .mixes, title: "Mixes") {
            if let mixes, !mixes.isEmpty {
                LazyVStack(spacing: 0) {
                    ForEach(Array(mixes.enumerated()), id: \.element.id) { i, t in
                        MixRow(track: t) { play(mixes, at: i) }
                            .modifier(SwipeToRemove(enabled: true, title: "Remove", actionName: "Remove from Mixes") {
                                app.mixes.remove([t.id])
                            })
                            // Outside the swipe: a greyed row inside it let taps on ··· through to the hidden Remove.
                            .greyed(app.greyed(track: t.id))
                    }
                }
                .padding(.top, -8)
            } else if mixes != nil {
                Text("Tracks of 30 minutes or more appear here.").font(.subheadline).foregroundStyle(Theme.accessoryDim)
            } else if let e = app.mixes.error {
                PageError(message: e) { Task { await app.mixes.load() } }
            } else {
                Spinner().frame(maxWidth: .infinity).padding(.top, 30)
            }
        }
        .task { if app.mixes.list == nil { await app.mixes.load() } }
    }

    private func play(_ mixes: [Track], at i: Int) {
        if app.explainGreyed(mixes[i]) { return }
        let rows = TrackShuffle.window(at: i, in: mixes.count)
        startPlaying(player, Array(mixes[rows]), at: i - rows.lowerBound, from: "Mixes", context: .mixes)
    }
}

private struct MixRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let track: Track
    let action: () -> Void
    var body: some View {
        let playing = player.current?.track.id == track.id
        let length = durationText(Int(track.durationInSeconds))
        HStack(spacing: 4) {
            Button(action: action) {
                HStack(spacing: 12) {
                    Cover(url: app.api?.url(app.catalog.artwork(track.album.id)?.small), radius: 8).frame(width: 64, height: 64)
                        .overlay { if playing { ArtPlayingBars(radius: 8) } }
                    VStack(alignment: .leading, spacing: 1) {
                        Text(track.title).font(.body).lineLimit(2).foregroundStyle(playing ? accent.playingText : Theme.fg)
                        Text("\(track.artistLine) · \(length)").font(.subheadline).foregroundStyle(Theme.accessoryDim).lineLimit(1)
                    }
                    .multilineTextAlignment(.leading)
                    .frame(maxWidth: .infinity, alignment: .leading)
                }
                .contentShape(Rectangle())
            }
            .buttonStyle(RowStyle())
            .accessibilityLabel("\(track.title), \(track.artistLine), \(length)")
            Menu { TrackMenuItems(track: track) } label: {
                Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(Theme.accessoryDim)
                    .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
            }
            .tint(Theme.fg).padding(.trailing, -12)
            .accessibilityLabel("More options for \(track.title)")
        }
        .padding(.vertical, 8).frame(minHeight: 80)
        .overlay(alignment: .bottom) { Hairline() }
    }
}
