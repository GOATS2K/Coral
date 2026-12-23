#if DEBUG
import SwiftUI

/// Task 457's design: Home with the first-analysis card, and Settings › Sound analysis with the server's time left.
/// Home is the real hub on Task 385's design library; the numbers are a large library's first analysis.
enum AnalysisNoticeDesign {
    enum Case: String, CaseIterable {
        case homeTime = "analysis-home", homeCount = "analysis-home-count", settings = "analysis-settings"
    }

    static let analysed = 6_200, total = 27_000
    /// About 2 h 45 min, in the app's total length format.
    static let secondsLeft = 9_900

    static var timeLeft: String { "About \(durationText(secondsLeft)) left" }
    static var count: String { "\(analysed.formatted()) of \(total.formatted())" }

    static var status: SoundAnalysis {
        .init(totalTracks: Int32(total), analysedTracks: Int32(analysed), failedTracks: 0,
              remainingTracks: Int32(total - analysed), analysing: true, maxConcurrentInstances: 4, cpuCores: 8)
    }

    struct Board: View {
        let c: Case
        @State private var app = LibraryListsDesign.app(.homeFavourites)
        @State private var player = Player()
        @State private var accent = Accent()

        var body: some View {
            Group {
                switch c {
                case .homeTime, .homeCount:
                    HubView(section: .home).environment(\.tabSection, .home)
                        .environment(\.homeAnalysisNotice, .init(fraction: Double(analysed) / Double(total),
                                                                 progress: c == .homeTime ? timeLeft : count))
                case .settings:
                    NavigationStack { SettingsBoard() }
                }
            }
            .environment(app)
            .environment(player)
            .environment(accent)
            .defaultAppStorage(LibraryListsDesign.store(.homeFavourites))
            .background(Theme.ground)
        }
    }

    /// Settings › Sound analysis as the page draws it, with a fixed status and time left.
    private struct SettingsBoard: View {
        var body: some View {
            SettingsPage {
                Text("Coral listens to each track once to find music that sounds alike.")
                    .font(.subheadline).foregroundStyle(Theme.accessoryDim).padding(.top, -16)
                    .fixedSize(horizontal: false, vertical: true)
                SoundAnalysisProgress(status: status, timeLeft: timeLeft)
                SettingsCard {
                    HStack(spacing: 8) {
                        Text("Tracks at once").font(.body)
                        Spacer(minLength: 8)
                        Text("4").font(.body).monospacedDigit()
                        PlusMinus(label: "Tracks analysed at once", value: .constant(4), range: 1...8)
                    }
                    .padding(.leading, 16).padding(.trailing, 14).padding(.vertical, 6).frame(minHeight: 52)
                } footer: {
                    "More is faster. It uses more of the server’s processor. The server has 8 cores."
                }
            }
            .navigationTitle("Sound analysis")
            .plainBack("Settings")
        }
    }
}

#Preview("Home, time left") { AnalysisNoticeDesign.Board(c: .homeTime) }
#Preview("Home, count") { AnalysisNoticeDesign.Board(c: .homeCount) }
#Preview("Sound analysis") { AnalysisNoticeDesign.Board(c: .settings) }
#Preview("Home, time left, light") { AnalysisNoticeDesign.Board(c: .homeTime).preferredColorScheme(.light) }
#endif
