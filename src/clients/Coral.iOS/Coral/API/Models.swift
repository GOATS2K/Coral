import Foundation

// The app's models are the types generated from the OpenAPI spec (Coral/API/Generated). These aliases give them the
// app's names; the extensions add what the views compute from them.

typealias Artwork = Components.Schemas.ArtworkDto
/// An album's or a search result's artist. Carries no role: album artists are all credited as main.
typealias ArtistRef = Components.Schemas.SimpleArtistDto
/// GET /api/artists and /api/favorites/artists: every artist with their release count and artwork.
typealias ArtistListItem = Components.Schemas.ArtistListItemDto
/// A track's artist, with its role on the track (main, guest, remixer).
typealias TrackArtist = Components.Schemas.ArtistWithRoleDto

/// "Various Artists" isn't an artist: never a link or a Go to target.
let variousArtists = "Various Artists"
typealias ArtistRole = Components.Schemas.ArtistRole
typealias Album = Components.Schemas.SimpleAlbumDto
typealias AlbumType = Components.Schemas.AlbumType
typealias AlbumDetail = Components.Schemas.AlbumDto
typealias Track = Components.Schemas.SimpleTrackDto
typealias ArtistDetail = Components.Schemas.ArtistDto
typealias SearchResult = Components.Schemas.SearchResult
typealias Playlist = Components.Schemas.PlaylistDto
typealias PlaylistTrack = Components.Schemas.PlaylistTrackDto
typealias AlbumRecommendation = Components.Schemas.AlbumRecommendationDto
/// A track hidden from recommendations, with its album art and when it was hidden.
typealias ExcludedTrack = Components.Schemas.ExcludedTrackDto
typealias LoginResponse = Components.Schemas.LoginResponse

extension ArtistRef: Identifiable {}
extension TrackArtist: Identifiable {}
extension Album: Identifiable {}
extension Track: Identifiable {}

extension Track {
    /// Every artist credited on the track for Go to artist: main artists first, then guests, then remixers. Never
    /// Various Artists.
    var creditedArtists: [TrackArtist] {
        let rank = { (r: ArtistRole) -> Int in switch r { case .main: 0; case .guest: 1; case .remixer: 2 } }
        var seen: Set<String> = []
        // An artist credited twice (main and remixer) shows once, in their first role.
        return artists.enumerated().filter { $0.element.name != variousArtists }
            .sorted { (rank($0.element.role), $0.offset) < (rank($1.element.role), $1.offset) }.map(\.element)
            .filter { seen.insert($0.id).inserted }
    }
}

/// An artist credit that `ArtistRef.line` can join.
protocol Credited {
    var name: String { get }
    var isMain: Bool { get }
}

extension ArtistRef: Credited {
    var isMain: Bool { true }

    /// The main artists (or everyone, when none is marked main), written as "DJ Marky, Pola & Bryson".
    static func line(_ artists: [some Credited]) -> String {
        let main = artists.filter(\.isMain)
        let names = (main.isEmpty ? artists : main).map(\.name)
        guard names.count > 1 else { return names.first ?? "" }
        return names.dropLast().joined(separator: ", ") + " & " + names.last!
    }
}

extension TrackArtist: Credited {
    var isMain: Bool { role == .main }
}

extension Album {
    /// The generator names the `type` property `_type`.
    var type: AlbumType? { _type }

    /// A compilation is typed Compilation, or has more than 3 Main album artists (`artists` holds only Main).
    var isCompilation: Bool { type == .compilation || artists.count > 3 }

    /// Compilations read "Various Artists"; otherwise the main artists, the last two
    /// joined with "&".
    var artistLine: String {
        isCompilation ? variousArtists : ArtistRef.line(artists)
    }
}

extension AlbumDetail {
    var album: Album {
        Album(id: id, name: name, artists: artists, _type: _type, releaseYear: releaseYear, releaseDate: releaseDate,
              artworks: artworks, createdAt: createdAt, favorited: favorited)
    }
}

extension Track {
    var artistLine: String { ArtistRef.line(artists) }

    /// Search returns full `TrackDto`s; the views show every track as the simpler `SimpleTrackDto`.
    init(_ t: Components.Schemas.TrackDto) {
        self.init(
            id: t.id, title: t.title, durationInSeconds: t.durationInSeconds, trackNumber: t.trackNumber, discNumber: t.discNumber,
            sortIndex: t.sortIndex, album: .init(id: t.album.id, name: t.album.name), artists: t.artists, genre: t.genre,
            genres: t.genres, favorited: t.favorited, format: t.format, key: t.key, mood: t.mood,
            bpm: t.bpm, bpmSource: t.bpmSource, valence: t.valence, energy: t.energy
        )
    }
}

extension Track {
    /// More like this for several tracks at once: the tracks their recommendation lists have in common, most
    /// shared first (then by how high they ranked), each title by the same artists once. Tracks only one list
    /// recommends are left out, unless there's a single list or nothing is shared.
    static func shared(_ lists: [[Track]]) -> [Track] { ranked(lists, sharedOnly: true) }

    /// Every seed's tracks, ranked as `shared` ranks them: by how many seeds have a track, then by summed rank.
    /// With `sharedOnly`, only tracks two or more seeds share (when there are any).
    static func ranked(_ lists: [[Track]], sharedOnly: Bool = false) -> [Track] {
        var count: [String: Int] = [:], rank: [String: Int] = [:], byId: [String: Track] = [:]
        for list in lists {
            for (i, t) in list.enumerated() {
                count[t.id, default: 0] += 1
                rank[t.id, default: 0] += i
                byId[t.id] = t
            }
        }
        let nonEmpty = lists.filter { !$0.isEmpty }.count
        var ids = Array(byId.keys)
        if sharedOnly, nonEmpty > 1, ids.contains(where: { count[$0]! > 1 }) { ids = ids.filter { count[$0]! > 1 } }
        ids.sort { (count[$0]!, -rank[$0]!, $0) > (count[$1]!, -rank[$1]!, $1) }
        var seen: Set<String> = []
        return ids.compactMap { byId[$0] }.filter { seen.insert($0.title.lowercased().trimmingCharacters(in: .whitespaces) + "|" + ArtistRef.line($0.artists).lowercased()).inserted }
    }

    /// More like this for a track: not the track itself or anything from its album, and each title by the same
    /// artists once (singles, EPs and compilations often carry the same track).
    static func moreLikeThis(_ recs: [Track], for current: Track) -> [Track] {
        var seen: Set<String> = []
        return recs.filter { t in
            guard t.id != current.id, t.album.id != current.album.id else { return false }
            let key = t.title.lowercased().trimmingCharacters(in: .whitespaces) + "|" + ArtistRef.line(t.artists).lowercased()
            return seen.insert(key).inserted
        }
    }
}

extension Track {
    /// An untagged disc (0) is disc 1, for headers and play order alike.
    var disc: Int { max(1, Int(discNumber)) }

    /// An album's tracks in play order: the server's `sortIndex` (disc, then track number, then file path), the
    /// tracks' given order on a tie.
    static func albumOrder(_ tracks: [Track]) -> [Track] {
        tracks.enumerated().sorted { ($0.element.sortIndex, $0.offset) < ($1.element.sortIndex, $1.offset) }.map(\.element)
    }
}
