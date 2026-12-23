import SwiftUI

/// Home's card while the first sound analysis runs (admins): the music is ready to play, and how far the analysis is.
/// Under the large title, on the 16pt margin. Plain values only: the caller decides when it shows.
struct AnalysisNoticeCard: View {
    /// Analysed tracks out of all tracks, 0 to 1.
    let fraction: Double
    /// "About 2 h 45 min left", or the count ("6,200 of 27,000") until the server knows the time.
    let progress: String
    let hide: () -> Void

    var body: some View {
        HStack(spacing: 12) {
            AnalysisRing(fraction: fraction)
            VStack(alignment: .leading, spacing: 2) {
                Text("Your music is ready to play.").font(.subheadline.weight(.semibold))
                // The progress keeps to one line: "About 2 h 45 min left" never breaks.
                Text("Coral is finding music that sounds alike · \(progress.replacingOccurrences(of: " ", with: "\u{00A0}"))")
                    .font(.subheadline).monospacedDigit().foregroundStyle(Theme.dim)
            }
            .fixedSize(horizontal: false, vertical: true)
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityElement(children: .combine)
            Button(action: hide) {
                Image(systemName: "xmark").font(.system(size: 13, weight: .semibold)).foregroundStyle(Theme.dim)
                    .frame(width: 44, height: 44)
            }
            .buttonStyle(IconButtonStyle())
            .accessibilityLabel("Hide")
        }
        .padding(.leading, 16).padding(.trailing, 4).padding(.vertical, 10)
        .frame(minHeight: 64)
        .glass(radius: 16)
    }
}

/// A 22pt ring with a 2.5pt line: the analysed part in the text colour over the track token.
private struct AnalysisRing: View {
    let fraction: Double
    var body: some View {
        ZStack {
            Circle().stroke(Theme.track, lineWidth: 2.5)
            Circle().trim(from: 0, to: min(1, max(0, fraction)))
                .stroke(Theme.fg, style: StrokeStyle(lineWidth: 2.5, lineCap: .round))
                .rotationEffect(.degrees(-90))
        }
        .frame(width: 19.5, height: 19.5)
        .frame(width: 22, height: 22)
        .accessibilityHidden(true)
    }
}

/// What Home's analysis card shows. Set only by the design previews until the card is wired to the server.
struct HomeAnalysisNotice: Equatable {
    let fraction: Double
    let progress: String
}

extension EnvironmentValues {
    @Entry var homeAnalysisNotice: HomeAnalysisNotice? = nil
}
