import Foundation

/// What the Tracks page shows: tracks in these keys and this tempo. `seed` is the track they should mix with.
struct MixFilter: Equatable {
    static let spreads = [2, 4, 6]

    private(set) var seed: Track?
    /// Empty: any key.
    var keys: [MusicalKey] = []
    var from: Double?
    var to: Double?
    /// The percent around the seed's tempo that `from` and `to` come from.
    private(set) var spread: Int?
    /// The sort picked for this seed. Nil: Most alike.
    var sort: String?

    init() {}

    /// The tracks that mix with this one: its key and the ones around it, and ±4 % of its tempo.
    init(from track: Track) {
        seed = track
        keys = track.musicalKey?.mixing ?? []
        if track.roundedBpm != nil { reach(4) }
    }

    var hasBpm: Bool { from != nil || to != nil }
    var isOn: Bool { seed != nil || !keys.isEmpty || hasBpm }

    /// The tempos a pitch fader reaches from the seed: ± this many percent. Nil: any.
    mutating func reach(_ percent: Int?) {
        (spread, from, to) = (percent, nil, nil)
        guard let percent, let bpm = seed?.bpm else { return }
        let part = bpm * Double(percent) / 100
        from = ((bpm - part) * 10).rounded() / 10
        to = ((bpm + part) * 10).rounded() / 10
    }

    /// The Key chip: "Key", "8A" or "8A and keys that mix".
    func keyChip(_ notation: KeyNotation) -> String {
        guard let key = picked else { return "Key" }
        return keys.count > 1 ? "\(key.name(notation)) and keys that mix" : key.name(notation)
    }

    /// The key picked in the Key sheet. With the keys that mix it is the second one, as on the wheel.
    var picked: MusicalKey? { keys.count > 1 ? keys[1] : keys.first }

    /// The BPM chip: "BPM", "172 to 176 BPM", "From 172 BPM" or "To 176 BPM".
    var bpmChip: String {
        switch (from, to) {
        case (nil, nil): "BPM"
        case (let f?, nil): "From \(Int(f.rounded())) BPM"
        case (nil, let t?): "To \(Int(t.rounded())) BPM"
        case (let f?, let t?): "\(Int(f.rounded())) to \(Int(t.rounded())) BPM"
        }
    }

    /// The card's choices, for what the seed has: "5 keys · ±4%", "8A · Any BPM".
    func choices(_ notation: KeyNotation) -> String {
        var parts: [String] = []
        if seed?.musicalKey != nil {
            parts.append(keys.isEmpty ? "Any key" : keys.count == 1 ? keys[0].name(notation) : "\(keys.count) keys")
        }
        if seed?.roundedBpm != nil { parts.append(spread.map { "±\($0)%" } ?? "Any BPM") }
        return parts.joined(separator: " · ")
    }
}
