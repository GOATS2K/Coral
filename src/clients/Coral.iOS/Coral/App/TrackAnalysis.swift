import SwiftUI

extension Track {
    var keyEstimated: Bool { key?.source == .estimated }
    var bpmEstimated: Bool { bpmSource == .estimated }

    /// The BPM, rounded. Nil when unknown.
    var roundedBpm: Int? { bpm.flatMap { $0 > 0 ? Int($0.rounded()) : nil } }

    /// Track details' Key value: both notations, Camelot first ("≈ 8A · A minor"), or "Unknown".
    var keyDetail: String {
        guard let key else { return "Unknown" }
        let text = "\(key.camelot) · \(key.name)"
        return keyEstimated ? "≈ \(text)" : text
    }

    /// Track details' BPM value: "174", "≈ 174" or "Unknown".
    var bpmDetail: String {
        guard let b = roundedBpm else { return "Unknown" }
        return bpmEstimated ? "≈ \(b)" : "\(b)"
    }

    /// Track details' Mood list as percents: the three moods (0 to 1), then valence and energy (1 to 9).
    var moodScores: [MoodScore] {
        var s: [MoodScore] = []
        if let mood {
            s += [MoodScore(label: "Aggressive", percent: Int((mood.aggressive * 100).rounded())),
                  MoodScore(label: "Relaxed", percent: Int((mood.relaxed * 100).rounded())),
                  MoodScore(label: "Happy", percent: Int((mood.happy * 100).rounded()))]
        }
        if let valence { s.append(MoodScore(label: "Valence", percent: Self.scalePercent(valence))) }
        if let energy { s.append(MoodScore(label: "Energy", percent: Self.scalePercent(energy))) }
        return s
    }

    /// A 1 to 9 value (valence or energy) as a percent of its scale: 1 is 0 %, 9 is 100 %.
    static func scalePercent(_ value: Float) -> Int { Int((min(max((value - 1) / 8, 0), 1) * 100).rounded()) }
}

struct MoodScore: Hashable {
    let label: String
    let percent: Int
}

/// A row of Track details' File section.
struct FileRow: Hashable {
    let label: String
    let value: String
    /// Under the label: a checksum, a filename or a folder.
    var below = false
}
