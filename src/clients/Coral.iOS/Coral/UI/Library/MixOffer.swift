import SwiftUI

/// On an album's page: the offer to make tracklists for its mixes, then what Coral does with them and what it found.
struct MixOffer: View {
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(\.scenePhase) private var scenePhase
    let album: String
    let tracks: [Track]

    private var list: Tracklists { app.tracklists }
    /// The page is in front and the server in reach: only then the card counts along.
    private var onScreen: Bool {
        scenePhase == .active && app.nav.tab == section && app.nav.path.last == .album(album) && !app.nav.nowPlayingOpen && !app.nav.accountOpen
            && !app.reachability.offline
    }

    var body: some View {
        let offered = tracks.map(\.id).filter { list.suggested.contains($0) }
        let working = tracks.compactMap { list.listed[$0.id] }.filter(\.state.working)
        let done = tracks.map(\.id).filter { list.found[$0] != nil }
        VStack(spacing: 12) {
            if !offered.isEmpty {
                let one = offered.count == 1
                MixCard(icon: .symbol("sparkles"), title: one ? "This looks like a mix." : "\(offered.count) tracks look like mixes.",
                        text: "Coral can detect the tracks if they are in your library.",
                        action: (one ? "Make a tracklist" : "Make tracklists", { list.make(offered) }), hide: { list.hideOffer(offered) })
            }
            if !working.isEmpty {
                work(working)
            } else if !done.isEmpty {
                let found = done.compactMap { list.found[$0] }
                    .reduce(into: MixFound()) { $0.known += $1.known; $0.maybe += $1.maybe; $0.total += $1.total }
                MixCard(icon: .symbol("waveform"), title: "Scan complete.", text: found.text, action: open(done)) { withAnimation(Theme.ease) { list.seen(done) } }
            }
        }
        .padding(.top, offered.isEmpty && working.isEmpty && done.isEmpty ? 0 : 20)
        .task(id: onScreen && !working.isEmpty) { if onScreen, !working.isEmpty { await list.follow(every: Poll.busyEvery) } }
    }

    /// The mix furthest on speaks for all: searching, else waiting, else learning.
    private func work(_ mixes: [Components.Schemas.MixSummaryDto]) -> MixCard {
        let only = "Coral can only find tracks that are in your library."
        if mixes.count == 1, let p = mixes[0].progress { return MixCard(p, action: open([mixes[0].trackId])) }
        let title: String, text: String
        if mixes.contains(where: { $0.state == .searching }) {
            title = mixes.count == 1 ? "Finding the tracks in this mix." : "Finding the tracks in \(mixes.count) mixes."
            text = "This can take a few minutes. \(only)"
        } else {
            title = mixes.contains { $0.state == .waiting } ? "Waiting for another mix to finish." : "Coral is still learning your library."
            text = only
        }
        return MixCard(icon: .spinner, title: title, text: text, action: open(mixes.map(\.trackId)))
    }

    /// With several mixes, each track's menu has it.
    private func open(_ ids: [String]) -> (title: String, run: () -> Void)? {
        ids.count == 1 ? ("Go to tracklist", { list.open(ids[0]) }) : nil
    }
}
