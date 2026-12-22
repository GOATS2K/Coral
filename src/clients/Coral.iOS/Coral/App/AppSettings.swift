import Foundation
import Observation

enum ThemeChoice: String, CaseIterable { case system = "System", light = "Light", dark = "Dark" }

/// Streaming quality: the files as they are, or a bitrate.
enum StreamQuality: String, CaseIterable {
    case original = "Original", k320 = "320 kbps", k256 = "256 kbps", k192 = "192 kbps", k128 = "128 kbps"
    var bitrate: Int? { self == .original ? nil : Int(rawValue.prefix(3)) }

    static func stored(_ key: String, default d: StreamQuality) -> StreamQuality {
        let raw = UserDefaults.standard.string(forKey: key) ?? ""
        // Older versions had one setting with "AAC 256" / "AAC 128".
        return StreamQuality(rawValue: raw) ?? StreamQuality(rawValue: raw.replacingOccurrences(of: "AAC ", with: "") + " kbps") ?? d
    }
}

/// The settings kept in UserDefaults: appearance, playback, playlists and downloads. Part of `AppModel`.
@MainActor @Observable
final class AppSettings {
    var theme = ThemeChoice(rawValue: UserDefaults.standard.string(forKey: "theme") ?? "") ?? .dark {
        didSet { UserDefaults.standard.set(theme.rawValue, forKey: "theme") }
    }
    /// One quality on Wi-Fi, one on mobile data (also used in Low Data Mode).
    var wifiQuality = StreamQuality.stored("quality", default: .original) {
        didSet { UserDefaults.standard.set(wifiQuality.rawValue, forKey: "quality") }
    }
    var mobileQuality = StreamQuality.stored("mobileQuality", default: .k192) {
        didSet { UserDefaults.standard.set(mobileQuality.rawValue, forKey: "mobileQuality") }
    }
    var gapless = UserDefaults.standard.object(forKey: "gapless") as? Bool ?? true {
        didSet { UserDefaults.standard.set(gapless, forKey: "gapless") }
    }
    /// "Load ahead": how many upcoming songs to download before they play (0–5).
    static let loadAheadRange = 0...5
    var loadAhead = UserDefaults.standard.object(forKey: "loadAhead") as? Int ?? 2 {
        didSet { UserDefaults.standard.set(loadAhead, forKey: "loadAhead") }
    }
    /// The Playlists tab's edit mode and sort ("recent" or "name").
    var playlistSort = UserDefaults.standard.string(forKey: "playlistSort") ?? "recent" {
        didSet { UserDefaults.standard.set(playlistSort, forKey: "playlistSort") }
    }
    var downloadQuality = DownloadQuality(rawValue: UserDefaults.standard.string(forKey: "downloadQuality") ?? "") ?? .ask {
        didSet { UserDefaults.standard.set(downloadQuality.rawValue, forKey: "downloadQuality") }
    }
    var downloadOnMobile = UserDefaults.standard.bool(forKey: "downloadOnMobile") {
        didSet { UserDefaults.standard.set(downloadOnMobile, forKey: "downloadOnMobile"); downloadOnMobileChanged() }
    }
    /// AppModel's downloads go on or wait when Download on mobile data changes.
    @ObservationIgnored var downloadOnMobileChanged: @MainActor () -> Void = {}
}
