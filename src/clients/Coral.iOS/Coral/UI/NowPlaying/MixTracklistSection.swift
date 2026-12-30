import SwiftUI

/// The tracklist of the playing mix, in place of More like this. It starts one tune before the playing one, so that
/// one is in view; the tunes before that come with Show earlier. What has played is dimmed.
struct MixTracklistSection: View {
    @Environment(Player.self) private var player
    @Environment(Accent.self) private var accent
    let list: MixTracklist
    @State private var all = false

    var body: some View {
        let playing = Set(player.mix.tunes.map(\.id))
        let now = list.lines.firstIndex { $0.id == player.mix.tunes.first?.id } ?? 0
        let from = all ? 0 : list.stepStart(before: now)
        VStack(alignment: .leading, spacing: 0) {
            Text("Tracklist").font(.headline)
                .frame(maxWidth: .infinity, minHeight: 36, alignment: .leading)
                .padding(.bottom, 6)
                .overlay(alignment: .bottom) { Theme.line.frame(height: 1) }
                .accessibilityAddTraits(.isHeader)
            if from > 0 {
                Button { withAnimation(Theme.ease) { all = true } } label: {
                    Text("Show earlier").font(.subheadline).foregroundStyle(accent.litText)
                        .frame(maxWidth: .infinity, minHeight: 44, alignment: .leading).contentShape(Rectangle())
                }
                .buttonStyle(.plain)
            }
            ForEach(Array(list.lines.enumerated().dropFirst(from)), id: \.element.id) { i, tune in
                let doubled = i + 1 < list.lines.count && list.lines[i + 1].over
                MixTuneRow(tune: tune, playing: playing.contains(tune.id), played: i < now, line: !doubled, lastStart: list.lastStart) {
                    player.seek(to: Double(tune.start))
                    player.setPaused(false)
                }
            }
        }
    }
}

/// 64pt: the start time ("w/" for a tune played over the one before), a 44pt cover, the title over the artist.
struct MixTuneRow: View {
    @Environment(AppModel.self) private var app
    @Environment(Accent.self) private var accent
    @Environment(\.dynamicTypeSize) private var size
    let tune: MixTune
    let playing: Bool
    let played: Bool
    /// The hairline under it: not between the tunes of a double.
    let line: Bool
    /// The start of the mix's last tune, its longest time: every row's time column is as wide as it, so the covers line up.
    let lastStart: Int32
    /// "Maybe · 3 matches" on the mix's page, where the menu has Choose track.
    var countMatches = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            LargeTextStack(spacing: 12) {
                HStack(spacing: 12) {
                    timeColumn.overlay(alignment: .leading) {
                        Text(tune.over ? "w/" : fmt(Double(tune.start))).font(.footnote).monospacedDigit()
                            .foregroundStyle(accent.secondary).lineLimit(1).fixedSize()
                    }
                    let cover = app.api?.url(tune.track?.album.artworks?.small)
                    Group {
                        // The bars alone, not over the no-cover tile's note.
                        if cover == nil, playing { Color.clear } else { Cover(url: cover, radius: 8) }
                    }
                    .frame(width: 44, height: 44)
                    .overlay { if playing { ArtPlayingBars(radius: 8) } }
                }
                VStack(alignment: .leading, spacing: 0) {
                    Text(tune.name).font(.body.weight(playing ? .semibold : .regular)).oneLine()
                        .foregroundStyle(playing ? accent.playingText : tune.unknown || tune.maybe ? accent.secondary : Theme.fg)
                    if !tune.artistLine.isEmpty || tune.maybe {
                        LargeTextStack(spacing: 6) {
                            if tune.maybe { MaybePill(matches: countMatches ? tune.matches.count : 1) }
                            Text(tune.artistLine).font(.subheadline).foregroundStyle(accent.secondary).oneLine()
                        }
                    }
                }
                .multilineTextAlignment(.leading).frame(maxWidth: .infinity, alignment: .leading)
            }
            .opacity(played ? 0.5 : 1)
            .padding(.vertical, 6).frame(minHeight: line ? 64 : 56)
        }
        .buttonStyle(RowStyle())
        .overlay(alignment: .bottom) { if line { hairline } }
        .accessibilityLabel([tune.name, tune.artistLine, tune.maybe && !tune.unknown ? "Maybe" : "", tune.over ? "played with the track before" : fmt(Double(tune.start)), playing ? "Playing" : ""].filter { !$0.isEmpty }.joined(separator: ", "))
        .accessibilityAddTraits(playing ? .isSelected : [])
        .accessibilityIdentifier("mix-tune-row")
    }

    /// The room for the time, empty.
    private var timeColumn: some View {
        Text(fmt(Double(lastStart))).font(.footnote).monospacedDigit().lineLimit(1).fixedSize().frame(minWidth: 38).hidden()
    }

    /// From the cover's edge. At the accessibility sizes the title is under the time, so the line doesn't follow the cover.
    private var hairline: some View {
        HStack(spacing: 12) {
            if size.isAccessibilitySize { Color.clear.frame(width: 38) } else { timeColumn }
            Theme.edge.opacity(1.6)
        }
        .frame(height: 0.5)
    }
}
