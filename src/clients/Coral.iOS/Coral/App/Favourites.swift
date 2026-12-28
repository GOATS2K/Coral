import Foundation
import Observation

/// What's a favourite, shared by every screen: Now playing's heart, the album and artist pages, the track menus
/// and the hub all read and change it here, so a change in one place shows everywhere at once. Each answer
/// starts from what the server sent with the item and is overridden once changed in the app.
@MainActor @Observable
final class Favourites {
    enum Kind { case track, album, artist }
    private var changed: [String: Bool] = [:]
    @ObservationIgnored weak var app: AppModel?

    private func key(_ kind: Kind, _ id: String) -> String { "\(kind):\(id)" }

    func isOn(_ kind: Kind, _ id: String, server: Bool) -> Bool { changed[key(kind, id)] ?? server }
    func track(_ t: Track) -> Bool { isOn(.track, t.id, server: t.favorited) }

    func isOn(_ f: NowShowing.Favourite) -> Bool { isOn(.track, f.id, server: f.server) }

    /// Changes it at once, then on the server; puts it back if the server refuses.
    func set(_ kind: Kind, _ id: String, _ on: Bool) {
        let k = key(kind, id), was = changed[k]
        changed[k] = on
        Task {
            let ok = (try? await app?.api?.run { c in
                switch (kind, on) {
                case (.track, true): _ = try await c.favoriteTrack(path: .init(trackId: id)).ok
                case (.track, false): _ = try await c.removeFavoriteTrack(path: .init(trackId: id)).ok
                case (.album, true): _ = try await c.favoriteAlbum(path: .init(albumId: id)).ok
                case (.album, false): _ = try await c.removeFavoriteAlbum(path: .init(albumId: id)).ok
                case (.artist, true): _ = try await c.favoriteArtist(path: .init(artistId: id)).ok
                case (.artist, false): _ = try await c.removeFavoriteArtist(path: .init(artistId: id)).ok
                }
            }) != nil
            if !ok { changed[k] = was } else { version += 1 }
        }
    }

    /// Signing out or in as someone else: forget local changes.
    func reset() { changed = [:] }

    /// Bumped after each change the server accepted: Favourites reloads on it.
    private(set) var version = 0
}
