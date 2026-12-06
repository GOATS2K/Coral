import CoralIntents
import ActivityKit
import SwiftUI
import WidgetKit

@main
struct CoralWidgets: WidgetBundle {
    var body: some Widget { DownloadLiveActivity() }
}

/// The download Live Activity, as drawn: R22LiveLockScreen (R89LiveQueue, R89LiveWaiting); R89LiveIslandExpanded
/// (supersedes R22LiveIslandExpanded); R22LiveIsland / R89LiveIslandWaiting compact; R89LiveIslandMinimal the ring alone.
struct DownloadLiveActivity: Widget {
    var body: some WidgetConfiguration {
        ActivityConfiguration(for: DownloadActivityAttributes.self) { context in
            DownloadCard(state: context.state, art: 48)
                .padding(16)
                .activityBackgroundTint(Color(red: 18 / 255, green: 20 / 255, blue: 24 / 255).opacity(0.75))
                .activitySystemActionForegroundColor(DownloadInk.fg)
                .widgetURL(DownloadCard.downloadsURL)
        } dynamicIsland: { context in
            let s = context.state
            return DynamicIsland {
                // R89LiveIslandExpanded: the lock card's cover row with a 36pt Stop circle at its end, then the
                // stats and bar. Anywhere else opens Downloads (the widget URL).
                DynamicIslandExpandedRegion(.leading) {
                    DownloadCard.Cover(art: s.art).frame(width: 52, height: 52)
                        .padding(.leading, 8)   // clears the Island’s corner: about 25pt from its edge (final53: the real corners win over the board’s 20)
                }
                DynamicIslandExpandedRegion(.center) {
                    DownloadCard.Titles(state: s).frame(maxWidth: .infinity, alignment: .leading)
                }
                DynamicIslandExpandedRegion(.trailing) {
                    Button(intent: StopDownloadsIntent()) {
                        Image(systemName: "stop.fill").font(.system(size: 10, weight: .semibold)).foregroundStyle(DownloadInk.fg)
                            .frame(width: 36, height: 36).background(Circle().fill(Color.white.opacity(0.14)))
                    }
                    .buttonStyle(.plain)
                    .accessibilityLabel("Stop downloads")
                    .frame(maxHeight: .infinity)
                    .padding(.trailing, 8)
                }
                DynamicIslandExpandedRegion(.bottom) {
                    DownloadCard.Stats(state: s)
                        .padding(.horizontal, 8).padding(.bottom, 6)   // about 25pt sides and 24pt below, inside the corners (final53)
                        .accessibilityElement(children: .ignore)
                        .accessibilityLabel(s.spoken + ". Opens Downloads.")
                }
            } compactLeading: {
                DownloadRing(fraction: s.fraction, waiting: s.waiting != nil)
                    .accessibilityHidden(false).accessibilityLabel(s.spokenShort)
            } compactTrailing: {
                Text("\(s.percent)%").font(.system(size: 13, weight: .semibold)).monospacedDigit()
                    .foregroundStyle(s.waiting != nil ? DownloadInk.dim : DownloadInk.percent)
                    .accessibilityHidden(true)
            } minimal: {
                DownloadRing(fraction: s.fraction, waiting: s.waiting != nil)
                    .accessibilityHidden(false).accessibilityLabel(s.spokenShort)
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

    var body: some View {
        VStack(spacing: 0) {
            HStack(spacing: 12) {
                Cover(art: state.art).frame(width: art, height: art)
                Titles(state: state)
                Spacer(minLength: 0)
            }
            Stats(state: state)
        }
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(state.spoken)
    }

    /// Title, then artist and (R89LiveQueue) " · N more after this": the artist truncates, the count stays whole.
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
        var top: CGFloat = 12
        var body: some View {
            VStack(spacing: 0) {
                HStack {
                    Text(state.stats)
                    Spacer(minLength: 8)
                    if let t = state.trailing { Text(t) }
                }
                .font(.system(size: 13)).monospacedDigit().foregroundStyle(DownloadInk.dim)
                .padding(.top, top)
                GeometryReader { g in
                    ZStack(alignment: .leading) {
                        Capsule().fill(Color.white.opacity(0.2))
                        Capsule().fill(state.waiting != nil ? DownloadInk.waiting : DownloadInk.coral)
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
