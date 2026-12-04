import Foundation

// Mirrors the DTOs in Coral.Dto. Fields the server sometimes omits are optional so decoding never fails on them.

struct Artwork: Codable, Hashable {
    let small: String
    let medium: String
    let original: String
    let colors: [String]?
}

struct ArtistRef: Codable, Hashable, Identifiable {
    let id: UUID
    let name: String
    let role: String?

    /// The main artists (or everyone, when none is marked main) as R17 writes them: "DJ Marky, Pola & Bryson".
    static func line(_ artists: [ArtistRef]) -> String {
        let main = artists.filter { $0.role == nil || $0.role == "Main" }
        let names = (main.isEmpty ? artists : main).map(\.name)
        guard names.count > 1 else { return names.first ?? "" }
        return names.dropLast().joined(separator: ", ") + " & " + names.last!
    }
}

struct Album: Codable, Hashable, Identifiable {
    let id: UUID
    let name: String
    let artists: [ArtistRef]
    let type: String?
    let releaseYear: Int?
    let artworks: Artwork?
    let createdAt: String
    let favorited: Bool?

    /// R17: compilations read "Various artists"; otherwise the main artists, the last two joined with "&".
    var artistLine: String {
        type == "Compilation" ? "Various artists" : ArtistRef.line(artists)
    }
}

struct AlbumDetail: Codable {
    let id: UUID
    let name: String
    let artists: [ArtistRef]
    let type: String?
    let releaseYear: Int?
    let artworks: Artwork?
    let createdAt: String
    let favorited: Bool?
    let tracks: [Track]

    var album: Album {
        Album(id: id, name: name, artists: artists, type: type, releaseYear: releaseYear, artworks: artworks, createdAt: createdAt, favorited: favorited)
    }
}

/// The album a track belongs to. SimpleTrackDto only sends id and name; TrackDto (search) also sends artwork.
struct TrackAlbum: Codable, Hashable {
    let id: UUID
    let name: String
    let artworks: Artwork?
}

struct Track: Codable, Hashable, Identifiable {
    let id: UUID
    let title: String
    let durationInSeconds: Int
    let trackNumber: Int
    let discNumber: Int
    let album: TrackAlbum
    let artists: [ArtistRef]
    let favorited: Bool?

    var artistLine: String { ArtistRef.line(artists) }
}

struct ArtistDetail: Codable {
    let id: UUID
    let name: String
    let favorited: Bool?
    let releases: [Album]
    let featuredIn: [Album]
    let remixerIn: [Album]
    let inCompilation: [Album]
}

struct SearchResult: Codable {
    let artists: [ArtistRef]
    let albums: [Album]
    let tracks: [Track]
}

struct Paginated<T: Codable>: Codable {
    let data: T
}

struct PlaylistTrack: Codable, Hashable {
    let id: UUID
    let position: Int
    let track: Track
}

struct Playlist: Codable {
    let id: UUID
    let name: String
    let tracks: [PlaylistTrack]
}

struct AlbumRecommendation: Codable, Hashable {
    let album: Album
    let similarityPercentage: Int
    let similarityLabel: String
}

struct StreamLink: Codable {
    let link: String
}

struct AuthStatus: Codable {
    let requiresSetup: Bool
    let isAuthenticated: Bool
}

struct User: Codable {
    let id: UUID
    let username: String
}

struct LoginResponse: Codable {
    let accessToken: String?
    let deviceId: UUID
    let user: User
}

struct ApiError: Codable {
    let message: String?
}
