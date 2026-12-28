import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

struct QueueItem: Identifiable, Hashable {
    /// Also the item's id on the playback hub, so every device names the same entry the same way.
    var id = UUID()
    let track: Track
    let artwork: Artwork?
    /// Played by autoplay from More like this, not queued by the user: the lists leave it out of the queue.
    var auto = false
    /// The user playlist it was played from: plays are logged against it.
    var playlist: String? = nil
    /// The playlist's entry it was played from, so the right copy moves when a track is there twice. Stays on this
    /// iPhone: an item from another device has none until the playlist is reordered (PlaylistQueueOrder).
    var entry: String? = nil
    /// The track it was recommended from (a More like this tap, autoplay or a radio), sent with its play.
    var seedTrackId: String? = nil
    /// The playlist it was suggested for (playlist recommendations), sent with its play. Stays on this iPhone.
    var seedPlaylistId: String? = nil
    /// Tapped in More like this: the hub lists it as queued. Other auto items are autoplay's.
    var picked = false
}

/// The album or playlist page the queue was started from. On that page Play becomes Pause.
struct PlaybackContext: Equatable {
    enum Kind: Equatable { case album, playlist, artist, radio, favourites, tracks, mixes, group(GroupKey) }
    let kind: Kind
    let id: String
    static func album(_ id: some CustomStringConvertible) -> Self { .init(kind: .album, id: id.description) }
    static func playlist(_ id: some CustomStringConvertible) -> Self { .init(kind: .playlist, id: id.description) }
    /// The artist page's Play and its Most played rows.
    static func artist(_ id: some CustomStringConvertible) -> Self { .init(kind: .artist, id: id.description) }
    /// Track radio, by its seed track. It has no page, so no page's Play turns into Pause.
    static func radio(_ trackId: some CustomStringConvertible) -> Self { .init(kind: .radio, id: trackId.description) }
    /// The Favourites, Tracks and Mixes pages: one each, so no id.
    static let favourites = Self(kind: .favourites, id: "")
    static let tracks = Self(kind: .tracks, id: "")
    static let mixes = Self(kind: .mixes, id: "")
    static func group(_ key: GroupKey) -> Self { .init(kind: .group(key), id: "") }
}
