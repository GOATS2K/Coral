import SwiftUI

/// A mix's page, like an album's: its cover, Play, and its tunes. A tap on a tune plays the mix from there.
struct MixPage: View {
    @Environment(Lighting.self) private var lighting: Lighting?
    @Environment(AppModel.self) private var app
    @Environment(\.tabSection) private var section
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let id: String
    @State private var choosing: MixTune?

    private var mix: Mix? { player.mix.mixes[id] }
    private var artwork: Artwork? { mix.flatMap { app.catalog.artwork($0.track.album.id) } }

    var body: some View {
        CoverPage(cover: ImageStore.fullSize(artwork, api: app.api, offline: app.reachability.offline),
                  coverLabel: mix.map { "Cover of \($0.track.album.name)" } ?? "",
                  back: app.backTitle(.mix(id), in: section), title: mix?.track.title) {
            if let mix { panel(mix) }
        } menu: {
            if let mix { TrackMenuItems(track: mix.track) }
        }
        .sheet(item: $choosing) { ChooseTrackSheet(tune: $0) }
        .onAppear { lighting?.lightPage(app.api?.url(artwork?.medium), in: section) }
    }

    private func panel(_ mix: Mix) -> some View {
        let t = mix.track, here = player.current?.track.id == id
        return VStack(alignment: .leading, spacing: 0) {
            HStack(alignment: .top, spacing: 12) {
                VStack(alignment: .leading, spacing: 1) {
                    Text(t.title).font(.title.weight(.bold)).tracking(-0.52)
                        .fixedSize(horizontal: false, vertical: true).accessibilityAddTraits(.isHeader)
                    Text(t.artistLine).font(.callout).foregroundStyle(accent.secondary)
                    Text(details(mix)).font(.footnote).monospacedDigit().foregroundStyle(accent.secondary)
                        .fixedSize(horizontal: false, vertical: true).padding(.top, 2)
                        .accessibilityLabel(details(mix, spoken: true))
                }
                .frame(maxWidth: .infinity, alignment: .leading)
                FavouriteButton(on: app.favourites.track(t), name: t.title) { app.favourites.set(.track, id, !$0) }
                    .padding(.top, -6).padding(.trailing, -10)
            }
            HStack {
                PlayPill(name: t.title, pause: here && !player.paused) { here ? player.toggle() : play(mix, from: 0) }
                    .disabled(app.greyed(track: id)).opacity(app.greyed(track: id) ? 0.4 : 1)
                Spacer(minLength: 8)
                DownloadCircle(name: t.title, item: app.downloads.item(.track, id)) {
                    if let q = app.settings.downloadQuality.query { app.downloads.download(track: t, artwork: artwork, quality: q) } else { app.nav.downloadTrack = t }
                }
            }
            .padding(.top, 16)
            if let card = MixCard(mix, again: {}) { card.padding(.top, 20) }
            if !mix.tunes.isEmpty { rows(mix).padding(.top, 16) }
            if mix.state == .ready, mix.known + mix.maybe == 0 {
                Text("Coral found no tracks from your library.").font(.subheadline).foregroundStyle(accent.secondary).padding(.top, 16)
            }
        }
        .padding(.horizontal, 16).padding(.top, 22).padding(.bottom, 32)
    }

    private func rows(_ mix: Mix) -> some View {
        let lines = MixTracklist(trackId: id, tunes: mix.tunes).lines
        let playing = player.playingMix?.trackId == id ? Set(player.mix.tunes.map(\.id)) : []
        return LazyVStack(spacing: 0) {
            ForEach(Array(lines.enumerated()), id: \.element.id) { i, tune in
                let doubled = i + 1 < lines.count && lines[i + 1].over
                HStack(spacing: 4) {
                    MixTuneRow(tune: player.mix.checked(tune), playing: playing.contains(tune.id), played: false, line: !doubled, countMatches: true) {
                        if !app.explainGreyed(mix.track) { play(mix, from: Double(tune.start)) }
                    }
                    if tune.track != nil || tune.matches.count > 1 { menu(tune) }
                }
                .greyed(app.greyed(track: id))
            }
        }
        .overlay(alignment: .top) { Theme.line.frame(height: 1) }
    }

    private func menu(_ tune: MixTune) -> some View {
        Menu {
            if player.mix.checked(tune).maybe {
                Button { withAnimation(Theme.ease) { player.mix.confirm(tune.id) } } label: { Label("This is right", systemImage: "checkmark") }
            }
            if tune.matches.count > 1 {
                Button { choosing = tune } label: { Label("Choose track", systemImage: "list.bullet") }
            }
            Divider()
            if let track = tune.track { TrackMenuItems(track: track) }
        } label: {
            Image(systemName: "ellipsis").font(.body.weight(.medium)).foregroundStyle(accent.secondary)
                .frame(minWidth: 44, minHeight: 44).contentShape(Rectangle())
        }
        .tint(Theme.fg).padding(.trailing, -10)
        .accessibilityLabel("More options for \(tune.name)")
    }

    private func play(_ mix: Mix, from start: Double) {
        if player.current?.track.id != id { player.play(tracks: [mix.track], from: mix.track.title) }
        player.seek(to: start)
        player.setPaused(false)
    }

    /// "Mix · 1 h 13 min · 19 of 38 tracks known · 2 maybe"
    private func details(_ mix: Mix, spoken: Bool = false) -> String {
        var parts = ["Mix", durationText(Int(mix.track.durationInSeconds), spoken: spoken)]
        if mix.known + mix.maybe > 0 { parts.append("\(mix.known) of \(plural(mix.tunes.count, "track")) known") }
        if mix.maybe > 0 { parts.append("\(mix.maybe) maybe") }
        return parts.joined(separator: " · ")
    }
}
