import CoralIntents
import SwiftUI

// The download Live Activity's views: the Lock Screen card and the expanded Island's row. Built into the app and
// the CoralWidgets extension, so the app's shot cases draw them too.

/// Cover, title and artist; the stats line with time left (or the waiting reason and "5 / 8"); a 6pt bar.
struct DownloadCard: View {
    static let downloadsURL = URL(string: "coral://downloads")!
    let state: DownloadActivityAttributes.ContentState
    let art: CGFloat
    /// The numbers are old (the activity's staleDate passed): "Updated 14:32" and a grey bar.
    var stale = false

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Cover(art: state.art).frame(width: art, height: art)
                Titles(state: state)
                Spacer(minLength: 0)
            }
            Stats(state: state, stale: stale)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(state.spoken(stale: stale))
    }

    /// Title, then artist and " · N more after this": the artist truncates, the count stays whole.
    struct Titles: View {
        let state: DownloadActivityAttributes.ContentState
        var body: some View {
            VStack(alignment: .leading, spacing: 0) {
                Text(state.title).font(.system(size: 17, weight: .semibold)).lineLimit(1).foregroundStyle(DownloadInk.fg)
                HStack(spacing: 0) {
                    Text(state.artist).lineLimit(1)
                    if state.more > 0 { Text(" · \(state.more) more after this").lineLimit(1).fixedSize().layoutPriority(1) }
                }
                .font(.system(size: 15)).foregroundStyle(DownloadInk.dim)
            }
            .accessibilityElement(children: .combine)
        }
    }

    struct Stats: View {
        let state: DownloadActivityAttributes.ContentState
        var stale = false
        var top: CGFloat = 12
        var body: some View {
            VStack(spacing: 0) {
                HStack {
                    Text(state.stats(stale: stale))
                    Spacer(minLength: 8)
                    if let t = state.trailing(stale: stale) { Text(t) }
                }
                .font(.system(size: 13)).monospacedDigit().foregroundStyle(DownloadInk.dim)
                .padding(.top, top)
                GeometryReader { g in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.2))
                        Capsule().fill(state.waiting != nil || stale ? DownloadInk.waiting : DownloadInk.coral)
                            .frame(width: g.size.width * min(1, max(0, state.fraction)))
                    }
                }
                .frame(height: 6).padding(.top, 8)
            }
        }
    }

    /// The expanded Island's top row: cover, titles and a 36pt Stop circle (a 44pt target), centred on one line.
    /// About 25pt from the Island's edges, clear of its corners (the Stop target is 4pt wider than its circle).
    struct IslandRow: View {
        let state: DownloadActivityAttributes.ContentState
        var body: some View {
            HStack(spacing: 12) {
                Cover(art: state.art).frame(width: 52, height: 52)
                Titles(state: state).frame(maxWidth: .infinity, alignment: .leading)
                Button(intent: StopDownloadsIntent()) {
                    Image(systemName: "stop.fill").font(.system(size: 10, weight: .semibold)).foregroundStyle(DownloadInk.fg)
                        .frame(width: 36, height: 36).background(Circle().fill(Color.white.opacity(0.14)))
                        .frame(width: 44, height: 44).contentShape(Circle())
                }
                .buttonStyle(.plain)
                .accessibilityLabel("Stop downloads")
            }
            .padding(.leading, 8).padding(.trailing, 4)
        }
    }

    struct Cover: View {
        let art: Data?
        var body: some View {
            Group {
                if let art, let i = UIImage(data: art) {
                    Image(uiImage: i).resizable().scaledToFill()
                } else {
                    ZStack { Color.white.opacity(0.1); Image(systemName: "music.note").foregroundStyle(DownloadInk.dim) }
                }
            }
            .clipShape(RoundedRectangle(cornerRadius: 10, style: .continuous))
            .accessibilityHidden(true)
        }
    }
}

#if DEBUG
/// The lock card and the expanded Island's row with fake data, downloading and stale (the numbers from the last
/// update, at 14:32). For the #Preview and the shot cases (live-card, live-island-row).
enum DownloadCardDesign {
    static let state = DownloadActivityAttributes.ContentState(
        title: "A Little While Longer", artist: "Lenzman", more: 2, done: 5, total: 8, fraction: 0.62, speed: 4.2e6,
        secondsLeft: 40, waiting: nil, art: nil,
        updated: Calendar.current.date(bySettingHour: 14, minute: 32, second: 0, of: .now))

    /// The Lock Screen card on the activity's tint, 16pt in, as the widget draws it.
    struct Card: View {
        var stale = false
        var body: some View {
            DownloadCard(state: state, art: 48, stale: stale)
                .padding(16)
                .background(Color(red: 18 / 255, green: 20 / 255, blue: 24 / 255).opacity(0.9), in: RoundedRectangle(cornerRadius: 24))
                .padding(16)
                .frame(maxWidth: .infinity, maxHeight: .infinity)
                .background(Color(white: 0.35).ignoresSafeArea())
                .environment(\.colorScheme, .dark)
        }
    }

    /// The expanded Island's content on black: the cover row, then the stats and bar, with the widget's insets.
    struct IslandRow: View {
        var stale = false
        var body: some View {
            VStack(spacing: 0) {
                DownloadCard.IslandRow(state: state)
                DownloadCard.Stats(state: state, stale: stale).padding(.horizontal, 8).padding(.bottom, 6)
            }
            .padding(.horizontal, 17).padding(.vertical, 20)
            .background(Color.black, in: RoundedRectangle(cornerRadius: 44))
            .padding(10)
            .frame(maxWidth: .infinity, maxHeight: .infinity, alignment: .top)
            .background(Color(white: 0.35).ignoresSafeArea())
            .environment(\.colorScheme, .dark)
        }
    }

    struct Board: View {
        var body: some View {
            VStack(spacing: 24) {
                DownloadCard(state: state, art: 48)
                DownloadCard(state: state, art: 48, stale: true)
                HStack(spacing: 24) {
                    DownloadRing(fraction: 0.62)
                    DownloadRing(fraction: 0.62, stale: true)
                }
            }
            .padding(16)
            .background(Color(red: 18 / 255, green: 20 / 255, blue: 24 / 255).opacity(0.9))
        }
    }
}

#Preview("Downloading and stale") { DownloadCardDesign.Board() }
#Preview("Island row, stale") { DownloadCardDesign.IslandRow(stale: true) }
#endif
