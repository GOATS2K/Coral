import SwiftUI

/// On an album's page: the offer to make tracklists for its mixes, then what Coral does with them and what it found.
struct MixOffer: View {
    @Environment(AppModel.self) private var app
    @Environment(Player.self) private var player
    let tracks: [Track]

    var body: some View {
        let offered = tracks.filter { player.mix.suggested.contains($0.id) }
        let mixes = tracks.compactMap { player.mix.mixes[$0.id] }
        VStack(spacing: 12) {
            if !offered.isEmpty {
                let one = offered.count == 1
                MixCard(icon: .symbol("sparkles"), title: one ? "This looks like a mix." : "\(offered.count) tracks look like mixes.",
                        text: "Coral can detect the tracks if they are in your library.",
                        action: (one ? "Make a tracklist" : "Make tracklists", {}), hide: { player.mix.suggested.subtract(offered.map(\.id)) })
            }
            ForEach(mixes, id: \.track.id) { mix in
                if var card = MixCard(mix, again: {}) {
                    let _ = card.action = open(mix)
                    card
                } else if player.mix.found.contains(mix.track.id) {
                    MixCard(icon: .symbol("waveform"), title: "Scan complete.", text: found(mix), action: open(mix)) { player.mix.found.remove(mix.track.id) }
                }
            }
        }
    }

    private func open(_ mix: Mix) -> (title: String, run: () -> Void) {
        ("Go to tracklist", { app.nav.path.append(.mix(mix.track.id)) })
    }

    private func found(_ mix: Mix) -> String {
        if mix.known + mix.maybe == 0 { return "No tracks found." }
        return "\(mix.known) of \(plural(mix.tunes.count, "track")) found\(mix.maybe > 0 ? ", \(mix.maybe) maybe" : "")."
    }
}
