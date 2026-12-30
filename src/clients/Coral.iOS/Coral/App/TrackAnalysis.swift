import SwiftUI

extension Track {
    var keyEstimated: Bool { key?.source == .estimated }
    var bpmEstimated: Bool { bpmSource == .estimated }

    /// The BPM, rounded. Nil when unknown.
    var roundedBpm: Int? { bpm.flatMap { $0 > 0 ? Int($0.rounded()) : nil } }

    var musicalKey: MusicalKey? { key.flatMap { MusicalKey($0.camelot) } }

    /// The key on a row: "8A", "≈ A minor". Nil when unknown.
    func keyText(_ notation: KeyNotation) -> String? {
        key.map { (keyEstimated ? "≈ " : "") + (notation == .camelot ? $0.camelot : $0.name) }
    }

    /// The BPM on a row: "174 BPM", "≈ 174 BPM". Nil when unknown.
    var bpmText: String? { roundedBpm.map { "\(bpmEstimated ? "≈ " : "")\($0) BPM" } }

    /// "8A · 174 BPM". Empty when both are unknown.
    func keyAndBpm(_ notation: KeyNotation) -> String { [keyText(notation), bpmText].compactMap { $0 }.joined(separator: " · ") }

    /// What VoiceOver says for them: "Estimated key 8A, 174 BPM".
    func keyAndBpmSpoken(_ notation: KeyNotation) -> String {
        let key = key.map { "\(keyEstimated ? "Estimated key" : "Key") \(notation == .camelot ? $0.camelot : $0.name)" }
        let bpm = roundedBpm.map { "\(bpmEstimated ? "Estimated " : "")\($0) BPM" }
        return [key, bpm].compactMap { $0 }.joined(separator: ", ")
    }

    /// Track details' Key value: both notations, the chosen one first ("≈ 8A · A minor"), or "Unknown".
    func keyDetail(_ notation: KeyNotation) -> String {
        guard let key else { return "Unknown" }
        let names = notation == .camelot ? [key.camelot, key.name] : [key.name, key.camelot]
        return (keyEstimated ? "≈ " : "") + names.joined(separator: " · ")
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
