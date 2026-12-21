import ActivityKit
import AppIntents
import SwiftUI

// The download Live Activity (lock screen card, compact, expanded and minimal Island, with queue and waiting
// states) and the in-app pill. Built into the app and the CoralWidgets extension.

struct DownloadActivityAttributes: ActivityAttributes {
    struct ContentState: Codable, Hashable {
        /// The item downloading now (the oldest in the queue).
        var title: String
        /// Its artist line, or its kind ("Artist", "Playlist") when it has none.
        var artist: String
        /// Items queued after this one.
        var more: Int
        var done: Int
        var total: Int
        var fraction: Double
        /// Bytes per second; 0 when not known yet.
        var speed: Double
        var secondsLeft: Double?
        /// Why it isn't downloading, e.g. "Waiting for Wi-Fi".
        var waiting: String?
        /// A small JPEG of the cover (a Live Activity can't load from the network).
        var art: Data?
        /// When the app sent these numbers. Once the activity is stale (its staleDate passed while Coral was
        /// suspended), the card shows "Updated 14:32" in place of the stats.
        var updated: Date?

        /// "14:32", in the phone's time format.
        var updatedTime: String { (updated ?? .now).formatted(date: .omitted, time: .shortened) }

        var subtitle: String { more > 0 ? "\(artist) · \(more) more after this" : artist }
        var percent: Int { Int((fraction * 100).rounded(.down)) }
        /// "5 / 8 downloaded • 4.2 MB/s", the waiting reason, or "Updated 14:32" once stale.
        func stats(stale: Bool) -> String {
            if stale { return "Updated \(updatedTime)" }
            if let waiting { return waiting }
            return "\(done) / \(total) downloaded" + (speed > 0 ? " • \(downloadSpeed(speed))" : "")
        }
        /// "40 s left", or "5 / 8" while waiting or stale.
        func trailing(stale: Bool) -> String? { stale || waiting != nil ? "\(done) / \(total)" : secondsLeft.map(downloadTimeLeft) }
        /// VoiceOver for the lock card: tracks, never songs.
        func spoken(stale: Bool) -> String {
            if stale { return "Coral download of \(title), updated \(updatedTime), \(done) of \(total) tracks downloaded" }
            if let waiting {
                return "Coral download of \(title) is \(waiting.prefix(1).lowercased() + waiting.dropFirst()), \(done) of \(total) tracks downloaded"
            }
            var s = "Coral is downloading \(title), \(done) of \(total) tracks downloaded"
            if more > 0 { s += ", \(more) more after this" }
            if speed > 0 { s += ", \(downloadSpeed(speed))" }
            if let secondsLeft { s += ", \(downloadTimeLeft(secondsLeft))" }
            return s
        }
        /// The compact and minimal Island.
        func spokenShort(stale: Bool) -> String {
            if stale { return "Coral download, updated \(updatedTime), \(percent) percent" }
            if let waiting { return "Coral download \(waiting.prefix(1).lowercased() + waiting.dropFirst()), \(percent) percent" }
            return "Coral downloading, \(percent) percent"
        }
    }
}

/// The Live Activity's colours (always dark).
enum DownloadInk {
    static let coral = Color(red: 1, green: 0x6B / 255, blue: 0x5E / 255)          // #FF6B5E
    static let percent = Color(red: 1, green: 0x8A / 255, blue: 0x80 / 255)        // #FF8A80
    static let dim = Color(red: 0xC9 / 255, green: 0xD0 / 255, blue: 0xD8 / 255)   // #C9D0D8
    static let fg = Color(red: 0xEE / 255, green: 0xF2 / 255, blue: 0xF6 / 255)    // #EEF2F6
    static let track = Color.white.opacity(0.22)
    static let waiting = Color.white.opacity(0.55)
}

/// The Island's 20pt ring: a 2.2pt track and coral arc with a down arrow; while waiting, the arc grey with
/// a pause glyph; when stale, the arc grey with the down arrow.
struct DownloadRing: View {
    var fraction: Double
    var waiting = false
    var stale = false
    var track: Color = DownloadInk.track
    var glyph: Color = DownloadInk.fg

    var body: some View {
        ZStack {
            Circle().stroke(track, lineWidth: 2.2)
            Circle().trim(from: 0, to: max(0.001, fraction))
                .stroke(waiting || stale ? DownloadInk.waiting : DownloadInk.coral, style: StrokeStyle(lineWidth: 2.2, lineCap: .round))
                .rotationEffect(.degrees(-90))
            Image(systemName: waiting ? "pause.fill" : "arrow.down")
                .font(.system(size: waiting ? 7 : 8, weight: .bold)).foregroundStyle(glyph)
        }
        .padding(1.1)
        .frame(width: 20, height: 20)
        .accessibilityHidden(true)
    }
}

/// "412 MB", "4.2 MB", "1.9 GB": one decimal for GB, and for MB under 10.
func byteSize(_ b: Int64) -> String {
    let gb = Double(b) / 1e9, mb = Double(b) / 1e6
    if gb >= 1 { return String(format: "%.1f GB", gb) }
    if mb >= 10 { return String(format: "%.0f MB", mb) }
    if mb >= 1 { return String(format: "%.1f MB", mb) }
    return String(format: "%.0f KB", Double(b) / 1e3)
}

func downloadSpeed(_ bytesPerSecond: Double) -> String { "\(byteSize(Int64(bytesPerSecond)))/s" }

func downloadTimeLeft(_ s: Double) -> String {
    if s < 60 { return "\(Int(s.rounded())) s left" }
    if s < 3600 { return "\(Int((s / 60).rounded())) min left" }
    return String(format: "%.0f h left", s / 3600)
}
