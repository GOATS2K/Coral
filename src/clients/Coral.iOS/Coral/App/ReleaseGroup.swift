import SwiftUI
import UIKit

func yearText(_ a: Album) -> String { a.releaseYear > 0 ? String(a.releaseYear) : "" }

/// The artist's releases split the way the artist page and Discography show them.
struct ReleaseGroup {
    let title: String
    let albums: [Album]

    private static func kindOrder(_ a: Album) -> Int {
        switch a.type { case .ep, .miniAlbum: 1; case .single: 2; default: 0 }
    }

    /// By release date, newest or oldest first, then albums, EPs, singles, then title.
    static func sorted(_ releases: [Album], newest: Bool = true) -> [Album] {
        ReleaseOrder.sort(releases, newest: newest) {
            if kindOrder($0) != kindOrder($1) { return kindOrder($0) < kindOrder($1) }
            return $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending
        }
    }

    static func own(_ releases: [Album], newest: Bool = true) -> [ReleaseGroup] {
        let sorted = Self.sorted(releases, newest: newest)
        return [ReleaseGroup(title: "Albums", albums: sorted.filter { kindOrder($0) == 0 }),
                ReleaseGroup(title: "EPs", albums: sorted.filter { kindOrder($0) == 1 }),
                ReleaseGroup(title: "Singles", albums: sorted.filter { kindOrder($0) == 2 })].filter { !$0.albums.isEmpty }
    }

    /// Offline: downloaded albums the artist is credited on but isn't the album artist of, in the section
    /// the server would put them in (LibraryService.GetArtist, deduplicated as `others`), so an album is never in
    /// different sections online and offline. The server keeps Main for the album artist and makes any other track
    /// credit Guest: a non-compilation is Featured in (or Remixer in for a remix credit only); a compilation is
    /// Remixer in when the artist remixed on it, else Appears in.
    @MainActor static func others(offline artist: String, own: [Album], library: OfflineLibrary, newest: Bool = true) -> [ReleaseGroup] {
        var seen = Set(own.map(\.id))
        var featured: [Album] = [], remixer: [Album] = [], appears: [Album] = []
        for a in sorted(library.albums(crediting: artist), newest: newest) where seen.insert(a.id).inserted {
            let roles = Set(library.tracks(album: a.id).flatMap { $0.artists.filter { $0.id == artist }.map(\.role) })
            let credited = roles.contains(.main) || roles.contains(.guest)
            // The server's test: type Compilation or the tag flag. The display rule of 4+ artists does not apply.
            if a.type == .compilation { if roles.contains(.remixer) { remixer.append(a) } else { appears.append(a) } }
            else if credited { featured.append(a) }
            else { remixer.append(a) }
        }
        return [ReleaseGroup(title: "Featured in", albums: featured), ReleaseGroup(title: "Remixer in", albums: remixer),
                ReleaseGroup(title: "Appears in", albums: appears)].filter { !$0.albums.isEmpty }
    }

    static func others(_ d: ArtistDetail, newest: Bool = true) -> [ReleaseGroup] {
        var seen = Set(d.releases.map(\.id))
        func fresh(_ a: [Album]) -> [Album] { sorted(a, newest: newest).filter { seen.insert($0.id).inserted } }
        return [ReleaseGroup(title: "Featured in", albums: fresh(d.featuredIn)),
                ReleaseGroup(title: "Remixer in", albums: fresh(d.remixerIn)),
                ReleaseGroup(title: "Appears in", albums: fresh(d.inCompilation))].filter { !$0.albums.isEmpty }
    }

    static func typeLabel(_ a: Album) -> String {
        switch a.type {
        case .ep, .miniAlbum: "EP"
        case .single: "Single"
        case .compilation: "Compilation"
        default: "Album"
        }
    }

    /// "EP · 2022"
    static func kindYear(_ a: Album) -> String {
        [typeLabel(a), yearText(a)].filter { !$0.isEmpty }.joined(separator: " · ")
    }
}
