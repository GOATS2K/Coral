import Foundation

/// How keys are written: Settings › Appearance › Key notation.
enum KeyNotation: String, CaseIterable {
    case camelot = "Camelot"
    case traditional = "Traditional"
    var example: String { self == .camelot ? "8A" : "A minor" }
}

/// A key on the Camelot wheel: "8A" is A minor. A is the minor side, B the major one.
struct MusicalKey: Hashable {
    enum Side: String, CaseIterable {
        case minor = "A", major = "B"
        var label: String { self == .minor ? "Minor" : "Major" }
    }

    /// 1 to 12.
    let number: Int
    let side: Side

    init(_ number: Int, _ side: Side) {
        self.number = number
        self.side = side
    }

    init?(_ camelot: String) {
        guard let side = Side(rawValue: String(camelot.suffix(1))), let n = Int(camelot.dropLast()), 1...12 ~= n else { return nil }
        self.init(n, side)
    }

    var camelot: String { "\(number)\(side.rawValue)" }
    var traditional: String { "\(tonic) \(side.label.lowercased())" }
    func name(_ notation: KeyNotation) -> String { notation == .camelot ? camelot : traditional }

    private var tonic: String { Self.tonics[side]![number - 1] }

    /// The keys that mix with it, in the order of the wheel: one step down, its own, one and two steps up, then its
    /// relative major or minor.
    var mixing: [MusicalKey] {
        let step = { (by: Int) in MusicalKey((number + by + 11) % 12 + 1, side) }
        return [step(-1), self, step(1), step(2), MusicalKey(number, side == .minor ? .major : .minor)]
    }

    /// What each of `mixing` is to this key.
    var mixingNames: [String] {
        ["One step down", "Same key", "One step up", "Two steps up", side == .minor ? "Relative major" : "Relative minor"]
    }

    /// The twelve keys of a side: along the wheel, or by note from A in Traditional.
    static func all(_ side: Side, _ notation: KeyNotation) -> [MusicalKey] {
        let keys = (1...12).map { MusicalKey($0, side) }
        return notation == .camelot ? keys : keys.sorted { notes.firstIndex(of: $0.tonic)! < notes.firstIndex(of: $1.tonic)! }
    }

    /// The names by Camelot number, as the server spells them.
    private static let tonics: [Side: [String]] = [
        .minor: ["G#", "Eb", "Bb", "F", "C", "G", "D", "A", "E", "B", "F#", "C#"],
        .major: ["B", "F#", "Db", "Ab", "Eb", "Bb", "F", "C", "G", "D", "A", "E"],
    ]
    private static let notes = ["A", "Bb", "B", "C", "C#", "Db", "D", "Eb", "E", "F", "F#", "G", "G#", "Ab"]
}
