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
                    DownloadCard.IslandRow(state: s)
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
