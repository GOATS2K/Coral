import Foundation

/// Task 152: loads what the app saved on the phone (downloads index, offline album details, playlists, history) after
/// the generated client made `sortIndex` and `genres` required. Tracks and album details saved before that can lack
/// them; this fills them in so they still decode, instead of the app silently dropping the user's downloads.
/// Server responses don't go through here: a field missing there is a server bug.
enum SavedJSON {
    /// Decodes `data` as is; when that fails, fills the missing fields and tries again.
    static func decode<T: Decodable>(_ type: T.Type, from data: Data) -> T? {
        if let value = try? JSONDecoder().decode(type, from: data) { return value }
        return try? JSONDecoder().decode(type, from: upgrade(data))
    }

    /// `data` with every track's missing `sortIndex` and `genres`, and every album detail's missing `genres`, filled.
    /// Returns `data` unchanged when it isn't JSON or nothing was missing.
    static func upgrade(_ data: Data) -> Data {
        guard let object = try? JSONSerialization.jsonObject(with: data, options: [.fragmentsAllowed]) else { return data }
        var changed = false
        let fixed = fill(object, &changed)
        guard changed, let out = try? JSONSerialization.data(withJSONObject: fixed, options: [.fragmentsAllowed]) else { return data }
        return out
    }

    private static func fill(_ value: Any, _ changed: inout Bool) -> Any {
        if let array = value as? [Any] { return array.map { fill($0, &changed) } }
        guard var dict = value as? [String: Any] else { return value }
        for (key, child) in dict { dict[key] = fill(child, &changed) }
        let isTrack = ["title", "durationInSeconds", "trackNumber", "discNumber"].allSatisfy { dict[$0] != nil }
        let isAlbumDetail = ["name", "releaseYear", "tracks"].allSatisfy { dict[$0] != nil }
        if (isTrack || isAlbumDetail), dict["genres"] == nil || dict["genres"] is NSNull {
            dict["genres"] = [Any]()
            changed = true
        }
        if isTrack, dict["sortIndex"] == nil || dict["sortIndex"] is NSNull {
            // The server's order (AlbumTrackOrder.cs): disc (none counts as disc 1), then track number.
            let disc = max(1, (dict["discNumber"] as? Int) ?? 1), number = max(0, (dict["trackNumber"] as? Int) ?? 0)
            dict["sortIndex"] = (disc - 1) * 1000 + number
            changed = true
        }
        return dict
    }
}
