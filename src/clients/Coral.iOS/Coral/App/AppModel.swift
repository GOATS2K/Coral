import Foundation
import Observation
import SwiftUI

@MainActor @Observable
final class AppModel {
    private(set) var api: CoralAPI? { didSet { if api != nil { reachability.watchServer() } else { reachability.stopWatching() } } }

    /// Downloads ask whether music or Play on keeps Coral running (`DownloadsAwake`).
    @ObservationIgnored weak var player: Player?

    /// The server's host name, for "Can't reach coral.home".
    var serverHost: String { api?.base.host() ?? server }
    private(set) var username = UserDefaults.standard.string(forKey: "username") ?? ""
    private(set) var server = UserDefaults.standard.string(forKey: "server") ?? ""

    /// The library's albums and artists as the app lists them.
    let catalog: Catalog
    // Until the next commit moves the call sites to `catalog`.
    var albums: [Album] { catalog.albums }
    var albumsById: [String: Album] { catalog.albumsById }
    var artists: [LibraryArtist] { catalog.artists }
    var artistIndex: ArtistIndex { catalog.artistIndex }
    var albumOrder: AlbumOrder { catalog.albumOrder }
    var libraryError: String? { catalog.libraryError }
    typealias LibraryAnswer = Catalog.LibraryAnswer
    @discardableResult
    func loadLibrary(fetch: @escaping @Sendable () async throws -> LibraryAnswer) async -> Bool { await catalog.loadLibrary(fetch: fetch) }
    func artwork(_ albumId: String) -> Artwork? { catalog.artwork(albumId) }
    func artistCover(_ artistId: String) -> Artwork? { catalog.artistCover(artistId) }
    func remember(_ track: Track) { catalog.remember(track) }
    #if DEBUG
    func design(artists: [LibraryArtist]) { catalog.design(artists: artists) }
    func design(albums: [Album]) { catalog.design(albums: albums) }
    #endif

    /// What is on screen: the tab, the stacks, and the sheets and notices over everything.
    let nav = Navigation()
    // Until the next commit moves the call sites to `nav`.
    var settingsOpensDownloads: Bool { get { nav.settingsOpensDownloads } set { nav.settingsOpensDownloads = newValue } }
    var toast: Toast? { get { nav.toast } set { nav.toast = newValue } }
    var heroStatusBar: Bool { get { nav.heroStatusBar } set { nav.heroStatusBar = newValue } }
    var queueNotice: QueueNotice? { get { nav.queueNotice } set { nav.queueNotice = newValue } }
    var offlineInfo: Bool { get { nav.offlineInfo } set { nav.offlineInfo = newValue } }
    var newPlaylist: NewPlaylistRequest? { get { nav.newPlaylist } set { nav.newPlaylist = newValue } }
    var addToPlaylist: Track? { get { nav.addToPlaylist } set { nav.addToPlaylist = newValue } }
    var trackDetails: Track? { get { nav.trackDetails } set { nav.trackDetails = newValue } }
    var downloadTrack: Track? { get { nav.downloadTrack } set { nav.downloadTrack = newValue } }
    var tab: Section { get { nav.tab } set { nav.tab = newValue } }
    var lastTab: Section { nav.lastTab }
    var stacks: [Section: TabPath] { nav.stacks }
    var path: [Route] { get { nav.path } set { nav.path = newValue } }
    var searchOpen: Bool { get { nav.searchOpen } set { nav.searchOpen = newValue } }
    var accountOpen: Bool { get { nav.accountOpen } set { nav.accountOpen = newValue } }
    var nowPlayingOpen: Bool { get { nav.nowPlayingOpen } set { nav.nowPlayingOpen = newValue } }

    /// Whether the server can be reached, and whether the phone is on mobile data.
    let reachability = Reachability()
    // Until the next commit moves the call sites to `reachability`.
    var offline: Bool { reachability.offline }
    var backOnline: Bool { reachability.backOnline }
    var onMobile: Bool { reachability.onMobile }
    var networkReturned: Int { reachability.networkReturned }
    var hubConnected: Bool { get { reachability.hubConnected } set { reachability.hubConnected = newValue } }
    var remote: RemoteControl? { get { reachability.remote } set { reachability.remote = newValue } }
    func checkServer() async { await reachability.checkServer() }
    func requestFailed() { reachability.requestFailed() }
    func countRequestFailure() { reachability.countRequestFailure() }
    func networkPath(up: Bool, mobile: Bool) async { await reachability.networkPath(up: up, mobile: mobile) }
    func reachable() { reachability.reachable() }
    nonisolated static func networkFailure(_ error: any Error) -> String? { Reachability.networkFailure(error) }

    /// The settings kept in UserDefaults.
    let settings = AppSettings()
    // Until the next commit moves the call sites to `settings`.
    var theme: ThemeChoice { get { settings.theme } set { settings.theme = newValue } }
    var wifiQuality: StreamQuality { get { settings.wifiQuality } set { settings.wifiQuality = newValue } }
    var mobileQuality: StreamQuality { get { settings.mobileQuality } set { settings.mobileQuality = newValue } }
    var gapless: Bool { get { settings.gapless } set { settings.gapless = newValue } }
    static var loadAheadRange: ClosedRange<Int> { AppSettings.loadAheadRange }
    var loadAhead: Int { get { settings.loadAhead } set { settings.loadAhead = newValue } }
    var playlistSort: String { get { settings.playlistSort } set { settings.playlistSort = newValue } }
    var downloadQuality: DownloadQuality { get { settings.downloadQuality } set { settings.downloadQuality = newValue } }
    var downloadOnMobile: Bool { get { settings.downloadOnMobile } set { settings.downloadOnMobile = newValue } }

    /// Albums kept on this phone.
    let downloads = Downloads(transport: DownloadSession.claim())
    let favourites = Favourites()
    /// The tracks hidden from recommendations.
    let recommendations = Recommendations()
    /// Like and Dislike on recommended tracks (task 324).
    let ratings = Ratings()
    let playlists: Playlists
    /// Every track (the Tracks page), loaded when first needed.
    let library = LibraryTracks()
    /// The downloaded music shown while offline, and the saved album list and details it's built from.
    let offlineLibrary: OfflineLibrary
    /// Where the history, album details, lists and playlists are saved (nil: nothing is loaded or saved).
    @ObservationIgnored let store: LibraryStore?
    /// The saved library is on screen. Until then, signed in, the root draws only the background, so an empty
    /// Home never flashes before it.
    private(set) var restored = false
    var quality: StreamQuality { reachability.onMobile ? mobileQuality : wifiQuality }
    /// The signed-in user's role on the server, once known (Settings shows the Server section to admins).
    private(set) var role: Components.Schemas.UserRole?

    /// What was played on this phone, and Home's lists from it.
    let listening: Listening

    /// The title a page shows in its navigation bar, and that the page above it carries on its back button (HIG).
    func title(_ r: Route) -> String {
        switch r {
        case .album(let id): albumsById[id]?.name ?? "Album"
        case .artist(_, let name): name
        case .discography: "Discography"
        case .playlist: "Favourites"
        case .tracks: "Tracks"
        case .recentlyPlayed: "Recently played"
        case .recentlyAdded: "Recently added"
        case .userPlaylist(let id): playlists.list?.first { $0.id == id }?.name ?? "Playlist"
        }
    }

    /// The back button's label on `r` in `section`'s stack: the page underneath it, or the tab's own title.
    func backTitle(_ r: Route, in section: Section) -> String {
        let path = nav.stacks[section]!.routes
        guard let i = path.lastIndex(of: r), i > 0 else { return (section == .search ? nav.lastTab : section).title }
        return title(path[i - 1])
    }

    init(store: LibraryStore? = .app) {
        #if DEBUG
        FakeStores.writeIfAsked()
        #endif
        self.store = store
        listening = Listening(store: store)
        catalog = Catalog(listening: listening, store: store)
        playlists = Playlists(store: store)
        offlineLibrary = OfflineLibrary(store: store)
        // After the -uitest-reset clear below is sent, and on every way out of init.
        defer { restore() }
        downloads.app = self
        settings.downloadOnMobileChanged = { [weak self] in self?.downloads.mobileChanged() }
        reachability.api = { [weak self] in self?.api }
        reachability.backAgain = { [weak self] in
            guard let self else { return }
            await playlists.load(); await loadLibrary()
        }
        reachability.mobileChanged = { [weak self] in self?.downloads.run() }
        reachability.startMonitor()
        favourites.app = self
        recommendations.app = self
        ratings.app = self
        playlists.app = self
        library.app = self
        offlineLibrary.app = self
        #if DEBUG
        if CommandLine.arguments.contains("-uitest-reset") {
            Keychain.set(nil, for: "token")
            UserDefaults.standard.removeObject(forKey: "server")
            UserDefaults.standard.removeObject(forKey: "username")
            UserDefaults.standard.removeObject(forKey: "localSignIn")
            // Every test starts with Downloaded only off online, and on offline.
            for k in ["albumsDownloadedOnly", "artistsDownloadedOnly", "playlistsDownloadedOnly", "searchDownloadedOnly"] {
                UserDefaults.standard.removeObject(forKey: k)
                UserDefaults.standard.removeObject(forKey: k + "Offline")
            }
            server = ""; username = ""
            listening.reset()
            // Every test starts with nothing on the phone; the tests that need a download make their own.
            downloads.removeAll()
        }
        // A signed-in session the UI tests made through the API (access and refresh token), stored as a sign-in stores
        // it, so a test of the session's own behaviour starts without typing the password.
        let testSession = ProcessInfo.processInfo.environment
        if let s = testSession["CORAL_UITEST_SESSION_SERVER"], let user = testSession["CORAL_UITEST_SESSION_USER"],
           let access = testSession["CORAL_UITEST_SESSION_TOKEN"], let refresh = testSession["CORAL_UITEST_SESSION_REFRESH"],
           let url = CoralAPI.normalize(s) {
            Keychain.set(access, for: "token")
            Keychain.set(refresh, for: "refreshToken")
            UserDefaults.standard.set(url.absoluteString, forKey: "server")
            UserDefaults.standard.set(user, forKey: "username")
            server = url.absoluteString; username = user
        }
        // Simulates a lapsed access token: the next request gets a 401 and has to go through /api/auth/refresh.
        if CommandLine.arguments.contains("-uitest-stale-token"), Keychain.get("token") != nil {
            Keychain.set("stale", for: "token")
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
            // Last launch's album list comes from the store (restore), so a launch with no server still lists
            // what's downloaded.
            api = makeAPI(url, token)
            AuthLog.add("restored session")
            downloads.resume()
            // The saved list is only a stand-in: fetch the server's now, or albums the server has since regrouped or
            // removed keep stale ids and their covers break (the saved list stays if the server can't be reached).
            Task { await loadLibrary() }
        }
    }

    /// Loads the saved library off the main thread and shows it in one step: the history first (the album order
    /// reads it), then the album and artist lists (signed in only, as before), the details and the playlists.
    private func restore() {
        guard let store else { restored = true; return }
        // A sign-out during the load deletes these rows: the old account's lists and playlists are then not shown or
        // kept as the next sign-in's base. (The history stays on sign-out, so it always applies.)
        let generation = catalog.libraryGeneration
        catalog.restoring = Task {
            let l = await store.load()
            listening.apply(l.history)
            await catalog.restore(albums: l.albums, artists: l.artists, signedIn: api != nil, generation: generation)
            if generation == catalog.libraryGeneration {
                offlineLibrary.apply(details: l.details, pinned: l.pinned)
                playlists.apply(list: l.playlists, favourites: l.favourites, details: l.playlistDetails)
            } else {
                // The covers stay on the phone after a sign-out, and so does their list.
                offlineLibrary.apply(details: [:], pinned: l.pinned)
            }
            restored = true
            #if DEBUG
            MainThreadMeter.mark("restored")
            #endif
            catalog.restoring = nil
            // Once per launch, with the downloads loaded: album details kept by nothing go.
            Task {
                await downloads.ready()
                await offlineLibrary.prune()
            }
        }
    }

    private func makeAPI(_ url: URL, _ token: String) -> CoralAPI {
        CoralAPI(base: url, token: token, refreshToken: Keychain.get("refreshToken"),
                 onTokens: { access, refresh in Keychain.set(access, for: "token"); Keychain.set(refresh, for: "refreshToken") },
                 onUnauthorized: { [weak self] in Task { @MainActor in self?.signOut() } },
                 onReachable: { [weak self] in Task { @MainActor in self?.reachable() } },
                 onUnreachable: { [weak self] in Task { @MainActor in self?.requestFailed() } })
    }

    func signIn(server: String, username: String, password: String) async throws {
        guard let url = CoralAPI.normalize(server) else { throw APIError.server("That doesn’t look like a server address.") }
        let deviceId = UserDefaults.standard.string(forKey: "deviceId")
        // No username and no password on a server that allows it: sign in as its owner, like the web and desktop clients.
        let local = username.isEmpty && password.isEmpty
        let res = local
            ? try await CoralAPI.localLogin(server: url, deviceId: deviceId)
            : try await CoralAPI.login(server: url, username: username, password: password, deviceId: deviceId)
        AuthLog.add(local ? "local sign in" : "sign in")
        guard let token = res.accessToken else { throw APIError.server("Couldn’t sign in. Try again.") }
        Keychain.set(token, for: "token")
        Keychain.set(res.refreshToken, for: "refreshToken")
        UserDefaults.standard.set(url.absoluteString, forKey: "server")
        UserDefaults.standard.set(res.user.username, forKey: "username")
        // After a local sign-in the sign-in screen leaves the username empty, so local sign-in works again.
        UserDefaults.standard.set(local, forKey: "localSignIn")
        UserDefaults.standard.set(res.deviceId, forKey: "deviceId")
        self.server = url.absoluteString
        self.username = res.user.username
        api = makeAPI(url, token)
        downloads.resume()
    }

    func signOut() {
        guard let api else { return }
        AuthLog.add("sign out")
        favourites.reset()
        recommendations.reset()
        ratings.reset()
        library.reset()
        Task { _ = try? await api.run { try await $0.logout() } }
        Keychain.set(nil, for: "token")
        Keychain.set(nil, for: "refreshToken")
        self.api = nil
        role = nil
        forgetLibrary()
        for s in stacks.values { s.routes = [] }
        tab = .home
        accountOpen = false
    }

    /// Sign out's part for the saved library: the lists, album details and playlists go, in memory and in the store,
    /// and a load or restore still running writes nothing (internal for CoralTests).
    func forgetLibrary() {
        playlists.reset()
        offlineLibrary.reset()
        catalog.forget()
    }

    /// Offline-first loading: shows `local` at once, then asks the server for at most `firstLoadTimeout`.
    /// A timeout or network failure counts toward offline (CoralAPI's onUnreachable).
    func loadFirst<V: Sendable>(_ loader: LocalFirst<V>, local: V?, _ call: @escaping @Sendable (Client) async throws -> V) async {
        guard let api, !offline else { return loader.show(local: local) }
        let t = CoralAPI.firstLoadTimeout
        // The call's own limit fires first and reports the failure; the loader's is a backstop.
        await loader.load(local: local, timeout: t + 1) { try await api.run(timeout: t, call) }
    }

    func loadLibrary() async {
        guard let api, !catalog.loading else { return }
        if role == nil { role = try? await api.run { try await $0.getCurrentUser().ok.body.json.role } }
        let loaded = await catalog.loadLibrary {
            let all = try await api.run { try await $0.allAlbums().ok.body.json }
            // Every artist the server lists, with release counts and artwork. A server without it
            // (or a failed call) keeps the last list, or the album artists.
            let list = try? await api.run { try await $0.artists(query: .init(limit: 100_000)).ok.body.json.data }
            return .init(albums: all, artists: list)
        }
        // As before: only after a load that reached the server, so offline sends nothing that's sure to fail.
        guard loaded else { return }
        Task { await offlineLibrary.sync() }
        Task { await recommendations.load() }
    }

    // Offline, everything stays listed; what has no files on the phone is greyed (.4) and doesn't play.

    func greyed(album id: String) -> Bool { offline && !downloads.hasAlbum(id) }

    /// What "Downloaded only" keeps: something with files on the phone, online or off.
    func hasFiles(track id: String) -> Bool { downloads.local(id) != nil }
    func hasFiles(album id: String) -> Bool { downloads.hasAlbum(id) }
    /// An artist counts only when a downloaded track credits them, so a compilation's
    /// one downloaded track doesn't bring in every artist on it, and "Various Artists" never does.
    /// Cached with the downloads' index (the Airplane Mode freeze: rebuilt per artist row, it was millions of steps
    /// per render with a big library).
    var downloadedArtistIds: Set<String> { downloads.localArtists }
    func hasFiles(artist id: String) -> Bool { downloadedArtistIds.contains(id) }

    /// Offline, downloading needs the server: a tap on Download says so (shared copy with desktop). True when offline.
    func explainOfflineDownload() -> Bool {
        guard offline else { return false }
        toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can download music when you’re back online.")
        return true
    }

    /// A tap on a greyed track says why it doesn't play. True when it was greyed.
    func explainGreyed(_ t: Track) -> Bool {
        guard greyed(track: t.id) else { return false }
        toast = Toast(symbol: "icloud.slash", title: t.title, detail: "It’ll play when you’re back online.", suffix: " isn’t downloaded")
        return true
    }
    func greyed(track id: String) -> Bool { offline && !hasFiles(track: id) }
    func greyed(artist id: String) -> Bool { offline && !hasFiles(artist: id) }
}

