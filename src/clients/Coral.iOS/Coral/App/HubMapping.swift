import Foundation
import os
import Observation

extension UUID {
    /// How the hub writes Guids.
    var hub: String { uuidString.lowercased() }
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
