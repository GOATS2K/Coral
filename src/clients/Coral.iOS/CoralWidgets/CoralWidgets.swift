import CoralIntents
import ActivityKit
import SwiftUI
import WidgetKit

@main
struct CoralWidgets: WidgetBundle {
    var body: some Widget { DownloadLiveActivity() }
}

/// The download Live Activity: the lock screen card (with the queue and waiting lines), the expanded Island, the
/// compact Island and the minimal Island (the ring alone).
struct DownloadLiveActivity: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: DownloadActivityAttributes.self) { context in
            DownloadCard(state: context.state, art: 48, stale: context.isStale)
                .padding(16)
                .activityBackgroundTint(Color(red: 18 / 255, green: 20 / 255, blue: 24 / 255).opacity(0.75))
                .activitySystemActionForegroundColor(DownloadInk.fg)
                .widgetURL(DownloadCard.downloadsURL)
        } dynamicIsland: { context in
            let s = context.state, stale = context.isStale
            return DynamicIsland {
                // Expanded Island: the lock card's cover row with a 36pt Stop circle at its end, then the
                // stats and bar. Anywhere else opens Downloads (the widget URL). Cover, titles and Stop are one row
                // in the center region, so the titles sit centred on the cover (split over the leading and center
                // regions, the titles sat about 9pt below the cover's middle).
                DynamicIslandExpandedRegion(.center) {
                    HStack(spacing: 12) {
                        DownloadCard.Cover(art: s.art).frame(width: 52, height: 52)
                        DownloadCard.Titles(state: s).frame(maxWidth: .infinity, alignment: .leading)
                        Button(intent: StopDownloadsIntent()) {
                            Image(systemName: "stop.fill").font(.system(size: 10, weight: .semibold)).foregroundStyle(DownloadInk.fg)
                                .frame(width: 36, height: 36).background(Circle().fill(Color.white.opacity(0.14)))
                                .frame(width: 44, height: 44).contentShape(Circle())
                        }
                        .buttonStyle(.plain)
                        .accessibilityLabel("Stop downloads")
                    }
                    // About 25pt from the Island’s edges, clear of its corners (the Stop target is 4pt wider than its circle).
                    .padding(.leading, 8).padding(.trailing, 4)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    DownloadCard.Stats(state: s, stale: stale)
                        .padding(.horizontal, 8).padding(.bottom, 6)   // about 25pt sides and 24pt below, inside the corners
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel(s.spoken(stale: stale) + ". Opens Downloads.")
                }
            } compactLeading: {
                DownloadRing(fraction: s.fraction, waiting: s.waiting != nil && !stale, stale: stale)
                    .accessibilityHidden(false).accessibilityLabel(s.spokenShort(stale: stale))
            } compactTrailing: {
                Text("\(s.percent)%").font(.system(size: 13, weight: .semibold)).monospacedDigit()
                    .foregroundStyle(s.waiting != nil || stale ? DownloadInk.dim : DownloadInk.percent)
                    .accessibilityHidden(true)
            } minimal: {
                DownloadRing(fraction: s.fraction, waiting: s.waiting != nil && !stale, stale: stale)
                    .accessibilityHidden(false).accessibilityLabel(s.spokenShort(stale: stale))
            }
            .widgetURL(DownloadCard.downloadsURL)
        }
    }
}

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
/// The lock card with fake data: downloading, and stale (the numbers from the last update, at 14:32).
private enum DownloadCardDesign {
    static let state = DownloadActivityAttributes.ContentState(
        title: "A Little While Longer", artist: "Lenzman", more: 2, done: 5, total: 8, fraction: 0.62, speed: 4.2e6,
        secondsLeft: 40, waiting: nil, art: nil,
        updated: Calendar.current.date(bySettingHour: 14, minute: 32, second: 0, of: .now))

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
#endif
