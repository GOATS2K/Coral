import Foundation
import Observation
import SwiftUI

enum ThemeChoice: String, CaseIterable { case system = "System", light = "Light", dark = "Dark" }

enum StreamQuality: String, CaseIterable {
    case original = "Original", aac256 = "AAC 256", aac128 = "AAC 128"
    var bitrate: Int? { switch self { case .original: nil; case .aac256: 256; case .aac128: 128 } }
}

/// An artist as the library shows it: grouped from the album list, like the prototype.
struct LibraryArtist: Identifiable, Hashable {
    let id: UUID
    let name: String
    let albums: [Album]
}

enum Route: Hashable {
    case album(UUID)
    case artist(UUID, String)
    case discography(UUID, String, filter: String = "All")
    case playlist
}

@MainActor @Observable
final class AppModel {
    private(set) var api: CoralAPI?
    private(set) var username = UserDefaults.standard.string(forKey: "username") ?? ""
    private(set) var server = UserDefaults.standard.string(forKey: "server") ?? ""

    var theme = ThemeChoice(rawValue: UserDefaults.standard.string(forKey: "theme") ?? "") ?? .system {
        didSet { UserDefaults.standard.set(theme.rawValue, forKey: "theme") }
    }
    var quality = StreamQuality(rawValue: UserDefaults.standard.string(forKey: "quality") ?? "") ?? .original {
        didSet { UserDefaults.standard.set(quality.rawValue, forKey: "quality") }
    }

    private(set) var albums: [Album] = []
    private(set) var albumsById: [UUID: Album] = [:]
    private(set) var artists: [LibraryArtist] = []
    private(set) var libraryError: String?
    private(set) var loading = false

    /// The tab bar's selection. Each library section keeps its own navigation stack.
    var tab: Section = .home { didSet { if tab != .search { lastTab = tab } } }
    private(set) var lastTab: Section = .home
    var paths: [Section: [Route]] = [:]
    /// The navigation stack of the visible tab.
    var path: [Route] {
        get { paths[tab] ?? [] }
        set { paths[tab] = newValue }
    }

    /// The title a page shows in its navigation bar, and that the page above it carries on its back button (HIG).
    func title(_ r: Route) -> String {
        switch r {
        case .album(let id): albumsById[id]?.name ?? "Album"
        case .artist(_, let name): name
        case .discography: "Discography"
        case .playlist: "Favourites"
        }
    }

    /// The back button's label on `r`: the page underneath it, or the tab's own title.
    func backTitle(_ r: Route) -> String {
        guard let i = path.lastIndex(of: r), i > 0 else { return (tab == .search ? lastTab : tab).title }
        return title(path[i - 1])
    }
    /// Search is the tab bar's search tab; closing it goes back to the section you came from.
    var searchOpen: Bool {
        get { tab == .search }
        set { tab = newValue ? .search : lastTab }
    }
    var accountOpen = false
    var nowPlayingOpen = false

    init() {
        #if DEBUG
        if CommandLine.arguments.contains("-uitest-reset") {
            Keychain.set(nil, for: "token")
            UserDefaults.standard.removeObject(forKey: "history")
            UserDefaults.standard.removeObject(forKey: "server")
            UserDefaults.standard.removeObject(forKey: "username")
            server = ""; username = ""
            history = History()
        }
        let env = ProcessInfo.processInfo.environment
        if let s = env["CORAL_DEBUG_SERVER"], let t = env["CORAL_DEBUG_TOKEN"], let url = CoralAPI.normalize(s) {
            server = url.absoluteString; username = "debug"
            api = makeAPI(url, t)
            return
        }
        #endif
        AuthLog.add("launch, server \(server.isEmpty ? "none" : "set")")
        if let url = CoralAPI.normalize(server), let token = Keychain.get("token") {
            api = makeAPI(url, token)
            AuthLog.add("restored session")
        }
    }

    private func makeAPI(_ url: URL, _ token: String) -> CoralAPI {
        CoralAPI(base: url, token: token, onUnauthorized: { [weak self] in Task { @MainActor in self?.signOut() } })
    }

    func signIn(server: String, username: String, password: String) async throws {
        guard let url = CoralAPI.normalize(server) else { throw APIError.server("That doesn’t look like a server address.") }
        let deviceId = UserDefaults.standard.string(forKey: "deviceId").flatMap(UUID.init)
        let res = try await CoralAPI.login(server: url, username: username, password: password, deviceId: deviceId)
        guard let token = res.accessToken else { throw APIError.server("The server didn’t return a token.") }
        Keychain.set(token, for: "token")
        UserDefaults.standard.set(url.absoluteString, forKey: "server")
        UserDefaults.standard.set(res.user.username, forKey: "username")
        UserDefaults.standard.set(res.deviceId.uuidString, forKey: "deviceId")
        self.server = url.absoluteString
        self.username = res.user.username
        api = makeAPI(url, token)
    }

    func signOut() {
        guard let api else { return }
        AuthLog.add("sign out")
        Task { await api.post("api/auth/logout") }
        Keychain.set(nil, for: "token")
        self.api = nil
        albums = []; albumsById = [:]; artists = []
        paths = [:]
        tab = .home
        accountOpen = false
    }

    func loadLibrary() async {
        guard let api, !loading else { return }
        loading = true
        defer { loading = false }
        do {
            let all: [Album] = try await api.get("api/albums/all")
            setAlbums(all)
            libraryError = nil
        } catch {
            libraryError = error.localizedDescription
        }
    }

    private func setAlbums(_ all: [Album]) {
        albums = all.sorted { $0.createdAt > $1.createdAt }
        albumsById = Dictionary(all.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        var groups: [UUID: (String, [Album])] = [:]
        for a in all {
            let main = a.artists.filter { $0.role == nil || $0.role == "Main" }
            for ar in (main.isEmpty ? a.artists : main) {
                groups[ar.id, default: (ar.name, [])].1.append(a)
            }
        }
        artists = groups.map { id, v in
            LibraryArtist(id: id, name: v.0, albums: v.1.sorted { ($0.releaseYear ?? 0) > ($1.releaseYear ?? 0) })
        }.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending }
    }

    func artwork(_ albumId: UUID) -> Artwork? { albumsById[albumId]?.artworks }

    func artistCover(_ artistId: UUID) -> Artwork? {
        artists.first { $0.id == artistId }?.albums.first { $0.artworks != nil }?.artworks
    }

    // MARK: Listening history, kept on this phone only (as in the prototype).

    private(set) var history = History.load()

    func remember(_ track: Track) {
        history.albums[track.album.id, default: 0] += 1
        for a in track.artists { history.artists[a.id, default: 0] += 1 }
        history.songs[track.id, default: 0] += 1
        history.songInfo[track.id] = track
        history.lastAlbum = track.album.id
        history.save()
    }

    /// The artist's songs you've played most on this phone (R33ArtistScrolled), most played first.
    func mostPlayed(artist: UUID) -> [Track] {
        history.songInfo.values
            .filter { t in t.artists.contains { $0.id == artist } }
            .sorted { (history.songs[$0.id] ?? 0, $1.title) > (history.songs[$1.id] ?? 0, $0.title) }
    }
}

struct History: Codable {
    var albums: [UUID: Int] = [:]
    var artists: [UUID: Int] = [:]
    var lastAlbum: UUID?
    /// Plays per song, and the song itself so the artist page can show it without asking the server.
    var songs: [UUID: Int] = [:]
    var songInfo: [UUID: Track] = [:]

    init() {}

    /// History saved before songs were counted has no songs keys.
    init(from decoder: Decoder) throws {
        let c = try decoder.container(keyedBy: CodingKeys.self)
        albums = try c.decodeIfPresent([UUID: Int].self, forKey: .albums) ?? [:]
        artists = try c.decodeIfPresent([UUID: Int].self, forKey: .artists) ?? [:]
        lastAlbum = try c.decodeIfPresent(UUID.self, forKey: .lastAlbum)
        songs = try c.decodeIfPresent([UUID: Int].self, forKey: .songs) ?? [:]
        songInfo = try c.decodeIfPresent([UUID: Track].self, forKey: .songInfo) ?? [:]
    }

    static func load() -> History {
        guard let d = UserDefaults.standard.data(forKey: "history"), let h = try? JSONDecoder().decode(History.self, from: d) else { return History() }
        return h
    }

    func save() {
        if let d = try? JSONEncoder().encode(self) { UserDefaults.standard.set(d, forKey: "history") }
    }
}

/// Tab bar sections (canvas round 12): four library sections and search.
enum Section: Int, CaseIterable, Hashable {
    case home, artists, albums, playlists, search

    static let library: [Section] = [.home, .artists, .albums, .playlists]

    var title: String {
        switch self {
        case .home: "Home"
        case .artists: "Artists"
        case .albums: "Albums"
        case .playlists: "Playlists"
        case .search: "Search"
        }
    }

    /// Outline icon in the asset catalog (canvas R12HubTabBar); "-on" is the selected weight.
    var tabImage: String { "tab-\(String(describing: self))" }

    var symbol: String {
        switch self {
        case .home: "house"
        case .artists: "person"
        case .albums: "square.stack"
        case .playlists: "music.note.list"
        case .search: "magnifyingglass"
        }
    }
}
