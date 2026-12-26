import Foundation
import os
import Observation

extension UUID {
    /// How the hub writes Guids.
    var hub: String { uuidString.lowercased() }
}

/// Gives every entry of a queue its own id. Another device can list the same id twice: the first entry keeps it, a later
/// one gets the next free id. The same ids in give the same ids out, so a queue shown again doesn't change.
struct UniqueIds {
    private var used: Set<UUID> = []
    private var last: [UUID: UUID] = [:]

    mutating func take(_ id: UUID) -> UUID {
        var free = last[id] ?? id
        while !used.insert(free).inserted { free = Self.next(free) }
        last[id] = free
        return free
    }

    /// The id plus one.
    private static func next(_ id: UUID) -> UUID {
        var bytes = id.uuid
        withUnsafeMutableBytes(of: &bytes) { b in
            for i in b.indices.reversed() {
                b[i] &+= 1
                if b[i] != 0 { break }
            }
        }
        return UUID(uuid: bytes)
    }
}

/// Positions on the hub are milliseconds in 32 bits.
enum HubPosition {
    static func ms(_ seconds: Double) -> Int { Int(min(max(0, seconds * 1000), Double(Int32.max))) }
    static func seconds(_ ms: Int) -> Double { Double(min(max(0, ms), Int(Int32.max))) / 1000 }
}

extension HubCommand {
    /// The field this kind of command needs and doesn't have.
    var missingField: String? {
        switch kind {
        case .Play, .Pause, .Next, .Previous: nil
        case .Seek: positionMs == nil ? "positionMs" : nil
        case .JumpTo, .Move: itemId == nil ? "itemId" : nil
        case .Remove: itemIds == nil ? "itemIds" : nil
        case .PlayTracks, .PlayNext, .AddToQueue, .PlayInterlude: trackIds == nil ? "trackIds" : nil
        case .SetShuffle, .SetAutoplay: on == nil ? "on" : nil
        case .SetRepeat: `repeat` == nil ? "repeat" : nil
        case .SetVolume: volume == nil ? "volume" : nil
        }
    }

    /// Where PlayTracks starts in the tracks the server has.
    var start: Int {
        let known = Set((tracks ?? []).map(\.id))
        return Player.start(at: startIndex ?? 0, in: trackIds ?? [], having: known.contains)
    }
}

extension Player.RepeatMode {
    var hub: HubRepeat {
        switch self { case .off: .Off; case .all: .All; case .one: .One }
    }
    init(_ hub: HubRepeat) {
        switch hub { case .Off: self = .off; case .All: self = .all; case .One: self = .one }
    }
}

extension Player {
    /// "Playing from …" for the hub. Pages this app has no hub kind for go as Other with their name; a radio as Other
    /// with its seed track id.
    static func hubContext(_ c: PlaybackContext?, source: String, playlist: String?) -> HubContext? {
        if let c {
            switch c.kind {
            case .album: return HubContext(kind: .Album, id: c.id)
            case .playlist: return HubContext(kind: .Playlist, id: c.id)
            case .artist: return HubContext(kind: .Artist, id: c.id)
            // The hub has no Radio kind: a radio goes as Other with its seed track, no name (as web and desktop).
            case .radio: return HubContext(kind: .Other, id: c.id)
            case .favourites: return HubContext(kind: .Favorites, name: source)
            case .tracks: return HubContext(kind: .Tracks, name: source)
            // No hub kind for a label, genre or year, or Mixes.
            case .group, .mixes: return HubContext(kind: .Other, name: source)
            }
        }
        if let playlist { return HubContext(kind: .Playlist, id: playlist) }
        return source.isEmpty ? HubContext(kind: .None) : HubContext(kind: .Other, name: source)
    }

    /// The page another device's queue came from, where this app has one (its Play turns into Pause).
    static func context(_ c: HubContext?) -> PlaybackContext? {
        guard let c else { return nil }
        if c.kind == .Favorites { return .favourites }
        if c.kind == .Tracks { return .tracks }
        guard let id = c.id else { return nil }
        switch c.kind {
        case .Album: return .album(id)
        case .Playlist: return .playlist(id)
        case .Artist: return .artist(id)
        default: return nil
        }
    }
}
