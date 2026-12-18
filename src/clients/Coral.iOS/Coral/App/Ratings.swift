import Foundation
import Observation

/// Thumbs up (Like) or down (Dislike) on a recommended track, for the seed it was recommended from.
enum Rating: String {
    case up = "Up", down = "Down"
}

/// Like and Dislike on tracks played from More like this, autoplay and radio (task 324, the server's
/// /api/recommendations/ratings from task 318).
///
/// DESIGN STUB (task 324): ratings live on this phone only, by track. The build keys them by seed and saves them
/// to the server.
@MainActor @Observable
final class Ratings {
    private(set) var byTrack: [String: Rating] = [:]

    func rating(_ trackId: String) -> Rating? { byTrack[trackId] }

    /// Rates a track; choosing the rating it already has clears it.
    func choose(_ r: Rating, for trackId: String) {
        byTrack[trackId] = byTrack[trackId] == r ? nil : r
    }

    func set(_ r: Rating?, for trackId: String) { byTrack[trackId] = r }

    /// The playing track can be rated when it came from More like this, autoplay or a radio. The radio's own first
    /// track can't.
    static func rateable(_ item: QueueItem?, context: PlaybackContext?) -> Bool {
        guard let item else { return false }
        if item.auto { return true }
        if let context, context.kind == .radio { return context.id != item.track.id }
        return false
    }
}
