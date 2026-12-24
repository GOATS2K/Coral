import SwiftUI

/// The album page's details: "Hip-Hop · 29 Sep 1998 · 16 tracks · 1 h 14 min". One line while it fits, and the genre
/// truncates before the rest. On a small phone or with large text it wraps.
struct AlbumDetailsLine: View {
    /// The genre most tracks share.
    let genre: String?
    let text: String
    /// What VoiceOver reads for `text`.
    let spoken: String
    /// The least of a genre worth showing; with less room the line wraps.
    @ScaledMetric(relativeTo: .footnote) private var genreWidth: CGFloat = 44

    var body: some View {
        ViewThatFits(in: .horizontal) {
            HStack(spacing: 0) {
                if let genre {
                    Text(genre).lineLimit(1).truncationMode(.tail).frame(idealWidth: genreWidth)
                    Text(" · ").fixedSize()
                }
                Text(text).fixedSize()
            }
            Text(Self.wrapping(line(text))).fixedSize(horizontal: false, vertical: true)
        }
        .font(.footnote).monospacedDigit()
        .accessibilityElement(children: .ignore)
        .accessibilityLabel(line(spoken))
    }

    /// The line with its breaks after a dot, and none inside a short part ("1 h 14 min"). A longer part ("29 de set. de
    /// 1998") can still break at a space: at the largest text size it is wider than a small phone.
    nonisolated static func wrapping(_ line: String) -> String {
        line.components(separatedBy: " · ")
            .map { $0.count <= 12 ? $0.replacingOccurrences(of: " ", with: "\u{A0}") : $0 }
            .joined(separator: "\u{A0}· ")
    }

    private func line(_ text: String) -> String { [genre, text].compactMap { $0 }.joined(separator: " · ") }
}
