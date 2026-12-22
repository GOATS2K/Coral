import SwiftUI

/// What "New downloads" (in Downloads settings) is set to: ask each time, or always one quality.
enum DownloadQuality: String, CaseIterable {
    case ask = "Ask", original = "Original quality", aac320 = "AAC 320 kbps"
    var query: String? { switch self { case .ask: nil; case .original: "original"; case .aac320: "aac:320" } }
}

enum DownloadFormat {
    static let lossless: Set<String> = ["flac", "alac", "wav", "aiff", "ape", "wavpack", "pcm", "dsd", "wmalossless"]

    /// The quality sheet's format line: "FLAC • 24-bit / 44.1kHz", "AAC • 44.1kHz", "FLAC • Mixed" when the tracks
    /// differ, "Mixed" across codecs; nil when any track's codec is unknown.
    static func line(_ tracks: [Track]) -> String? {
        let formats = tracks.map(\.format)
        guard !formats.isEmpty, formats.allSatisfy({ $0.codec != nil }) else { return nil }
        let codecs = Set(formats.compactMap { $0.codec?.lowercased() })
        guard codecs.count == 1, let codec = codecs.first else { return "Mixed" }
        let name = codec.uppercased()
        let rates = Set(formats.map(\.sampleRate))
        let rate = rates.count == 1 ? khz(Int(rates.first!)) : nil
        if lossless.contains(codec) {
            let depths = Set(formats.map(\.bitDepth))
            guard let rate, depths.count == 1, let depth = depths.first ?? nil else { return "\(name) • Mixed" }
            return "\(name) • \(depth)-bit / \(rate)"
        }
        guard let rate else { return "\(name) • Mixed" }
        // Lossy files show their bitrate too.
        let rates2 = Set(formats.map(\.bitrate))
        if rates2.count == 1, let kbps = rates2.first, kbps > 0 { return "\(name) • \(kbps) kbps / \(rate)" }
        return "\(name) • \(rate)"
    }

    private static func khz(_ hz: Int) -> String {
        let k = Double(hz) / 1000
        return k.rounded() == k ? "\(Int(k))kHz" : String(format: "%.1fkHz", k)
    }

    static func hasLossless(_ tracks: [Track]) -> Bool { tracks.contains { lossless.contains($0.format.codec?.lowercased() ?? "") } }

    /// The size estimate from each track's bitrate and length.
    static func originalBytes(_ tracks: [Track]) -> Int64 {
        tracks.reduce(Int64(0)) { sum, t in sum + bytes(kbps: Int64(t.format.bitrate), t) }
    }

    private static func bytes(kbps: Int64, _ t: Track) -> Int64 { kbps * 125 * Int64(t.durationInSeconds) }

    /// AAC 320 for lossless tracks; lossy tracks download as they are (never lossy to lossy).
    static func aacBytes(_ tracks: [Track]) -> Int64 {
        tracks.reduce(Int64(0)) { sum, t in
            let lossless = lossless.contains(t.format.codec?.lowercased() ?? "")
            return sum + bytes(kbps: lossless ? 320 : Int64(t.format.bitrate), t)
        }
    }

    static var freeBytes: Int64? {
        let home = URL(fileURLWithPath: NSHomeDirectory())
        return (try? home.resourceValues(forKeys: [.volumeAvailableCapacityForImportantUsageKey]))?.volumeAvailableCapacityForImportantUsage
    }
}
