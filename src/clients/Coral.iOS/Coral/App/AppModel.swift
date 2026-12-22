import Foundation
import Network
import Observation
import SwiftUI

enum ThemeChoice: String, CaseIterable { case system = "System", light = "Light", dark = "Dark" }

/// Streaming quality: the files as they are, or a bitrate.
enum StreamQuality: String, CaseIterable {
    case original = "Original", k320 = "320 kbps", k256 = "256 kbps", k192 = "192 kbps", k128 = "128 kbps"
    var bitrate: Int? { self == .original ? nil : Int(rawValue.prefix(3)) }

    static func stored(_ key: String, default d: StreamQuality) -> StreamQuality {
        let raw = UserDefaults.standard.string(forKey: key) ?? ""
        // Older versions had one setting with "AAC 256" / "AAC 128".
        return StreamQuality(rawValue: raw) ?? StreamQuality(rawValue: raw.replacingOccurrences(of: "AAC ", with: "") + " kbps") ?? d
    }
}

/// An artist as the library shows it: grouped from the album list, like the prototype.
struct LibraryArtist: Identifiable, Hashable {
    let id: String
    let name: String
    /// Albums from the album list that credit the artist as an album artist (the artist page's fallback).
    let albums: [Album]
    /// The server's count of every album the artist is credited on, any role and type.
    var releaseCount: Int? = nil
    /// The newest credited album's artwork, from the server's artist list.
    var artwork: Artwork? = nil

    init(id: String, name: String, albums: [Album], releaseCount: Int? = nil, artwork: Artwork? = nil) {
        self.id = id; self.name = name; self.albums = albums; self.releaseCount = releaseCount; self.artwork = artwork
    }

    /// "N releases" from the server's count. An older server without the artist list gives no count; then the album
    /// list's albums are counted.
    var countText: String { plural(releaseCount ?? albums.count, "release") }
    /// The server's artist artwork, or the first album cover.
    var cover: Artwork? { artwork ?? albums.first { $0.artworks != nil }?.artworks }
}

enum Route: Hashable {
    case album(String)
    case artist(String, String)
    case discography(String, String, filter: String = "All")
    case playlist
    case tracks
    case recentlyPlayed
    case recentlyAdded
    /// One of the user's playlists.
    case userPlaylist(String)
}

@MainActor @Observable
final class AppModel {
    /// The offline card's Downloads button: Settings opens straight onto its Downloads page.
    var settingsOpensDownloads = false
    private(set) var api: CoralAPI? { didSet { if api != nil { watchServer() } else { probing?.cancel(); offline = false } } }

    // MARK: Offline

    /// The server can't be reached: no network, or the server (often over Tailscale) dropped while Wi-Fi stays up.
    private(set) var offline = false {
        didSet {
            guard offline != oldValue else { return }
            if !offline {
                backOnline = true; Task { try? await Task.sleep(for: .seconds(3)); backOnline = false }
                // Lists refill in place when the server is back.
                Task { await playlists.load(); await loadLibrary() }
            }
        }
    }
    /// "Back online" for a few seconds after the server comes back.
    private(set) var backOnline = false
    /// The greyed-track notice and other short notices.
    var toast: Toast?
    /// An album or playlist page's art is behind the status bar (see HeroStatusBar).
    var heroStatusBar = false
    var queueNotice: QueueNotice?
    /// The offline info sheet is open.
    var offlineInfo = false
    @ObservationIgnored private var probing: Task<Void, Never>?
    @ObservationIgnored private var failures = FailureCount()
    /// The phone has no network path (NWPath not satisfied).
    @ObservationIgnored private var noNetwork = false
    /// Told when the network path comes and goes, so the playback hub drops or reconnects at once.
    @ObservationIgnored weak var remote: RemoteControl?
    /// Downloads ask whether music or Play on keeps Coral running (`DownloadsAwake`).
    @ObservationIgnored weak var player: Player?

    /// Asks the server every 30 seconds while online, every 8 while not, and whenever the network changes.
    func watchServer() {
        probing?.cancel()
        probing = Task { [weak self] in
            while !Task.isCancelled {
                guard let self else { return }
                await self.checkServer()
                // A first failure is checked again soon rather than shown.
                try? await Task.sleep(for: .seconds(self.failures.count == 1 ? 2 : self.offline ? 8 : 30))
            }
        }
    }

    /// Any answer from the server counts as reachable.
    func checkServer() async {
        #if DEBUG
        if CommandLine.arguments.contains("-uitest-offline") { offline = true; return }
        #endif
        guard let api else { return }
        // No network path at all (Airplane Mode without Wi-Fi): nothing remote can answer, whatever the hub last said.
        if noNetwork {
            if !offline { PlayLog.add("offline: no network path") }
            offline = true
            return
        }
        // Real traffic wins: while the playback hub is connected the server is reachable, whatever a side request says.
        if hubConnected { return reachable() }
        // The API's own client on an /api path, for at most 4 s (CoralAPI.probeTimeout): a HEAD to the server root on
        // its own session failed on the user's setup while the API and the hub worked.
        let started = Date()
        if let error = await api.probe() {
            let elapsed = String(format: "%.1f", Date().timeIntervalSince(started))
            guard let why = Self.networkFailure(error) else {
                Log.network.error("server probe failed after \(elapsed, privacy: .public) s: \(error.localizedDescription, privacy: .public)")
                return
            }
            Log.network.error("server probe failed after \(elapsed, privacy: .public) s: \(String(describing: why), privacy: .public)")
            failed(why)
        } else {
            reachable()
        }
    }

    /// The probe's failure as a short reason when it was the network's (no answer, or none in time); nil for
    /// anything else, e.g. a cancelled probe (the app went to the background), which says nothing.
    nonisolated static func networkFailure(_ error: any Error) -> String? {
        if (error as? APIError) == .timedOut { return "timed out" }
        guard let code = (error as? URLError)?.code else { return nil }
        let network: Set<URLError.Code> = [.notConnectedToInternet, .cannotConnectToHost, .cannotFindHost, .timedOut,
                                            .networkConnectionLost, .dnsLookupFailed, .internationalRoamingOff, .dataNotAllowed]
        return network.contains(code) ? "URLError \(code.rawValue)" : nil
    }

    /// A probe or a request failed on the network. Two in a row (the next probe comes 2 s after the first):
    /// one dropped request isn't offline.
    private func failed(_ why: String) {
        if failures.fail() {
            if !offline { PlayLog.add("offline: two failures in a row, last \(why)") }
            offline = true
        }
    }

    /// A page's request failed on the network (no answer, or none in time; CoralAPI's onUnreachable). Counts like a
    /// failed probe, so the app goes offline when every request fails, without waiting for the next 30 s probe; the
    /// first one is checked again at once.
    func requestFailed() {
        guard api != nil else { return }
        countRequestFailure()
    }

    /// `requestFailed` once signed in (internal for CoralTests).
    func countRequestFailure() {
        guard !offline else { return }
        let first = failures.count == 0
        failed("request failed")
        if first { Task { await checkServer() } }
    }

    /// Bumped when the phone gets a network path back: pages whose load failed try again.
    private(set) var networkReturned = 0

    /// NWPathMonitor's news: the phone has a network path (`up`), on mobile data or Low Data Mode (`mobile`).
    func networkPath(up: Bool, mobile: Bool) async {
        if onMobile != mobile { onMobile = mobile }
        if up == noNetwork {
            noNetwork = !up
            Log.network.info("network path \(up ? "back" : "lost", privacy: .public)")
            remote?.networkChanged(available: up)
            if up { networkReturned += 1 }
        }
        await checkServer()
    }

    /// The playback hub's WebSocket is up (set by RemoteControl). While it is, the app isn't offline.
    var hubConnected = false {
        // Dropped: check now rather than at the next 30 s probe.
        didSet { if hubConnected { reachable() } else if oldValue { Task { await checkServer() } } }
    }

    /// Any successful request (or the playback hub connecting) shows the server is there.
    func reachable() {
        guard !noNetwork else { return }
        #if DEBUG
        // Forced offline for UI tests stays offline, whatever answers.
        if CommandLine.arguments.contains("-uitest-offline") { return }
        #endif
        failures.reset()
        if offline { offline = false }
    }

    /// The server's host name, for "Can't reach coral.home".
    var serverHost: String { api?.base.host() ?? server }
    private(set) var username = UserDefaults.standard.string(forKey: "username") ?? ""
    private(set) var server = UserDefaults.standard.string(forKey: "server") ?? ""

    var theme = ThemeChoice(rawValue: UserDefaults.standard.string(forKey: "theme") ?? "") ?? .dark {
        didSet { UserDefaults.standard.set(theme.rawValue, forKey: "theme") }
    }
    /// How Now playing shows a title too long for one line: Settings › Appearance › Now playing.
    var nowPlayingTitle = NowPlayingTitle(rawValue: UserDefaults.standard.string(forKey: "nowPlayingTitle") ?? "") ?? .scroll {
        didSet { UserDefaults.standard.set(nowPlayingTitle.rawValue, forKey: "nowPlayingTitle") }
    }
    /// The time at the right end of Now playing's seek bar: Settings › Appearance › Now playing.
    var nowPlayingTime = NowPlayingTime(rawValue: UserDefaults.standard.string(forKey: "nowPlayingTime") ?? "") ?? .remaining {
        didSet { UserDefaults.standard.set(nowPlayingTime.rawValue, forKey: "nowPlayingTime") }
    }
    /// One quality on Wi-Fi, one on mobile data (also used in Low Data Mode).
    var wifiQuality = StreamQuality.stored("quality", default: .original) {
        didSet { UserDefaults.standard.set(wifiQuality.rawValue, forKey: "quality") }
    }
    var mobileQuality = StreamQuality.stored("mobileQuality", default: .k192) {
        didSet { UserDefaults.standard.set(mobileQuality.rawValue, forKey: "mobileQuality") }
    }
    var gapless = UserDefaults.standard.object(forKey: "gapless") as? Bool ?? true {
        didSet { UserDefaults.standard.set(gapless, forKey: "gapless") }
    }
    /// "Load ahead": how many upcoming songs to download before they play (0–5).
    static let loadAheadRange = 0...5
    var loadAhead = UserDefaults.standard.object(forKey: "loadAhead") as? Int ?? 2 {
        didSet { UserDefaults.standard.set(loadAhead, forKey: "loadAhead") }
    }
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
    /// The launch's load of the saved library (loadLibrary waits for it, so it compares with what's saved).
    @ObservationIgnored private var restoring: Task<Void, Never>?
    /// New playlist and Add to playlist, presented over everything.
    var newPlaylist: NewPlaylistRequest?
    var addToPlaylist: Track?
    /// Track details (key, BPM, mood), from a track menu or Now playing's More options.
    var trackDetails: Track?
    /// A track's Download when New downloads is Ask: the quality sheet.
    var downloadTrack: Track?
    /// The Playlists tab's edit mode and sort ("recent" or "name").
    var playlistSort = UserDefaults.standard.string(forKey: "playlistSort") ?? "recent" {
        didSet { UserDefaults.standard.set(playlistSort, forKey: "playlistSort") }
    }
    var downloadQuality = DownloadQuality(rawValue: UserDefaults.standard.string(forKey: "downloadQuality") ?? "") ?? .ask {
        didSet { UserDefaults.standard.set(downloadQuality.rawValue, forKey: "downloadQuality") }
    }
    var downloadOnMobile = UserDefaults.standard.bool(forKey: "downloadOnMobile") {
        didSet { UserDefaults.standard.set(downloadOnMobile, forKey: "downloadOnMobile"); downloads.mobileChanged() }
    }
    /// On mobile data or in Low Data Mode.
    /// Both ways: on Wi-Fi the downloads go on; on mobile data their rows say "Waiting for Wi-Fi" (or go on).
    private(set) var onMobile = false { didSet { if onMobile != oldValue { downloads.run() } } }
    @ObservationIgnored private let network = NWPathMonitor()
    var quality: StreamQuality { onMobile ? mobileQuality : wifiQuality }
    /// The signed-in user's role on the server, once known (Settings shows the Server section to admins).
    private(set) var role: Components.Schemas.UserRole?

    private(set) var albums: [Album] = [] { didSet { albumOrder.update(albums: albums, played: listening.history.albumPlayed) } }
    private(set) var albumsById: [String: Album] = [:]
    private(set) var artists: [LibraryArtist] = [] { didSet { artistIndex.update(artists: artists); listening.update(artists: artists) } }
    /// `artists` grouped by letter for the Artists tab, built once per change to the list.
    let artistIndex = ArtistIndex()
    /// `albums` in each Albums tab sort, built once per change.
    let albumOrder = AlbumOrder()
    /// What was played on this phone, and Home's lists from it.
    let listening: Listening
    /// The server's artist list as last loaded (nil until a server that has it answers).
    @ObservationIgnored private var artistList: [ArtistListItem]?
    /// The server's album list as last loaded, in its order (what the store keeps).
    @ObservationIgnored private var serverAlbums: [Album] = []
    /// `albums` and `artists` show `serverAlbums` and `artistList` (false until the first lists are set).
    @ObservationIgnored private var listsShown = false
    /// Bumped on sign out: a library load that ends after it writes nothing.
    @ObservationIgnored private var libraryGeneration = 0
    private(set) var libraryError: String?
    @ObservationIgnored private var loading = false
    #if DEBUG
    /// A preview or shot case set its own albums or artists: the saved ones don't replace them.
    @ObservationIgnored private var designed = false
    #endif

    /// The tab bar's selection. Each library section keeps its own navigation stack.
    var tab: Section = .home { didSet { if tab != .search { lastTab = tab } } }
    private(set) var lastTab: Section = .home
    /// Each tab's navigation stack, search's too. The dictionary never changes, only the stacks in it.
    let stacks: [Section: TabPath] = Dictionary(uniqueKeysWithValues: Section.allCases.map { ($0, TabPath()) })
    /// The navigation stack of the visible tab (for actions: a view that shows a stack reads its own tab's).
    var path: [Route] {
        get { stacks[tab]!.routes }
        set { stacks[tab]!.routes = newValue }
    }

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
        let path = stacks[section]!.routes
        guard let i = path.lastIndex(of: r), i > 0 else { return (section == .search ? lastTab : section).title }
        return title(path[i - 1])
    }
    /// Search is the tab bar's search tab; closing it goes back to the section you came from.
    var searchOpen: Bool {
        get { tab == .search }
        set { tab = newValue ? .search : lastTab }
    }
    var accountOpen = false
    var nowPlayingOpen = false

    init(store: LibraryStore? = .app) {
        #if DEBUG
        FakeStores.writeIfAsked()
        #endif
        self.store = store
        listening = Listening(store: store)
        playlists = Playlists(store: store)
        offlineLibrary = OfflineLibrary(store: store)
        // After the -uitest-reset clear below is sent, and on every way out of init.
        defer { restore() }
        downloads.app = self
        favourites.app = self
        recommendations.app = self
        ratings.app = self
        playlists.app = self
        library.app = self
        offlineLibrary.app = self
        // @Sendable: the monitor calls this on its own queue.
        network.pathUpdateHandler = { @Sendable [weak self] path in
            let mobile = path.isExpensive || path.isConstrained, up = path.status == .satisfied
            Task { @MainActor in await self?.networkPath(up: up, mobile: mobile) }
        }
        network.start(queue: .global(qos: .utility))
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
        let generation = libraryGeneration
        restoring = Task {
            let l = await store.load()
            listening.apply(l.history)
            if generation == libraryGeneration, serverAlbums.isEmpty, !designedLists {
                // What the rows hold, so the first load compares with them (signed out too: a later sign-in then
                // writes only what differs).
                serverAlbums = l.albums
                artistList = l.artists
                if api != nil {
                    let lists = await Task.detached(priority: .userInitiated) { LibraryLists.build(l.albums, artistList: l.artists) }.value
                    if generation == libraryGeneration { show(lists) }
                }
            }
            if generation == libraryGeneration {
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
            restoring = nil
            // Once per launch, with the downloads loaded: album details kept by nothing go.
            Task {
                await downloads.ready()
                await offlineLibrary.prune()
            }
        }
    }

    private var designedLists: Bool {
        #if DEBUG
        designed
        #else
        false
        #endif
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
        albums = []; albumsById = [:]; artists = []
        serverAlbums = []; artistList = nil; listsShown = false; libraryGeneration += 1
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
        guard let api, !loading else { return }
        if role == nil { role = try? await api.run { try await $0.getCurrentUser().ok.body.json.role } }
        let loaded = await loadLibrary {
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

    /// The server's lists, as `loadLibrary` fetches them.
    struct LibraryAnswer: Sendable {
        var albums: [Album]
        /// nil: the server has no artist list (or the call failed).
        var artists: [ArtistListItem]?
    }

    /// `loadLibrary` with the request passed in (tests give their own). The answer is compared with what's shown off
    /// the main thread: when nothing changed, nothing is assigned and nothing is written. True when the lists loaded
    /// (false: another load was running, the fetch failed, or a sign-out came in between).
    @discardableResult
    func loadLibrary(fetch: @escaping @Sendable () async throws -> LibraryAnswer) async -> Bool {
        guard !loading else { return false }
        loading = true
        defer { loading = false }
        await restoring?.value
        let generation = libraryGeneration
        do {
            let answer = try await fetch()
            let oldAlbums = serverAlbums, oldList = artistList, shown = listsShown
            let newList = answer.artists ?? oldList
            let refresh = await Task.detached(priority: .userInitiated) {
                LibraryRefresh.make(oldAlbums: oldAlbums, newAlbums: answer.albums, oldArtists: oldList, newArtists: newList, show: !shown)
            }.value
            guard generation == libraryGeneration else { return false }
            if let d = refresh.albums { store?.send(.albums(d)) }
            if let d = refresh.artists { store?.send(.artists(d)) }
            if let lists = refresh.lists {
                serverAlbums = answer.albums
                artistList = newList
                show(lists)
            }
            Log.library.info("library loaded, \(answer.albums.count, privacy: .public) albums, \(newList?.count ?? 0, privacy: .public) listed artists\(refresh.lists == nil ? ", unchanged" : "", privacy: .public)")
            if libraryError != nil { libraryError = nil }
            return true
        } catch {
            guard generation == libraryGeneration else { return false }
            let e = error.localizedDescription
            if libraryError != e { libraryError = e }
            return false
        }
    }

    /// Sets the lists built off the main thread, in one step each.
    private func show(_ lists: LibraryLists) {
        listsShown = true
        albumsById = lists.albumsById
        albums = lists.albums
        artists = lists.artists
    }

    private func setAlbums(_ all: [Album]) { show(LibraryLists.build(all, artistList: artistList)) }

    func artwork(_ albumId: String) -> Artwork? { albumsById[albumId]?.artworks }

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
    #if DEBUG
    /// Previews and shot cases: a fixed artist list, no server.
    func design(artists: [LibraryArtist]) { designed = true; self.artists = artists }
    /// Previews and shot cases: a fixed album list (and its artists), no server.
    func design(albums: [Album]) { designed = true; setAlbums(albums) }
    #endif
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

    func artistCover(_ artistId: String) -> Artwork? {
        artistIndex.byId[artistId]?.cover
    }

    // MARK: Listening history, kept on this phone only (as in the prototype).

    /// A track started: the history counts it, and Recently played moves its album to the front.
    func remember(_ track: Track) {
        let now = Date().timeIntervalSince1970
        listening.remember(track, at: now)
        albumOrder.played(track.album.id, at: now)
    }
}

/// The library's lists as the app shows them, built from the server's albums and artist list. Built off the main
/// thread.
struct LibraryLists: Sendable {
    var albums: [Album]
    var albumsById: [String: Album]
    var artists: [LibraryArtist]

    nonisolated static func build(_ all: [Album], artistList: [ArtistListItem]?) -> LibraryLists {
        let albumsById = Dictionary(all.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        var groups: [String: (String, [Album])] = [:]
        for a in all {
            for ar in a.artists {
                groups[ar.id, default: (ar.name, [])].1.append(a)
            }
        }
        let byYear = { (v: [Album]) in v.sorted { $0.releaseYear > $1.releaseYear } }
        let built: [LibraryArtist] = if let artistList {
            artistList.map { LibraryArtist(id: $0.id, name: $0.name, albums: byYear(groups[$0.id]?.1 ?? []),
                                           releaseCount: Int($0.releaseCount), artwork: $0.artwork) }
        } else {
            groups.map { id, v in LibraryArtist(id: id, name: v.0, albums: byYear(v.1)) }
        }
        return LibraryLists(albums: all.sorted { $0.createdAt > $1.createdAt }, albumsById: albumsById,
                            artists: built.sorted { $0.name.localizedCaseInsensitiveCompare($1.name) == .orderedAscending })
    }
}

/// What a library load changes: the rows to write, and the lists to show (nil when nothing changed).
struct LibraryRefresh: Sendable {
    var albums: RowDiff<Album>?
    var artists: RowDiff<ArtistListItem>?
    var lists: LibraryLists?

    /// `show`: build the lists even when nothing changed (none are on screen yet).
    nonisolated static func make(oldAlbums: [Album], newAlbums: [Album], oldArtists: [ArtistListItem]?, newArtists: [ArtistListItem]?,
                                 show: Bool = false) -> LibraryRefresh {
        var r = LibraryRefresh()
        if oldAlbums != newAlbums { r.albums = .make(old: oldAlbums, new: newAlbums, id: \.id) }
        if oldArtists != newArtists, let newArtists { r.artists = .make(old: oldArtists ?? [], new: newArtists, id: \.id) }
        if show || oldAlbums != newAlbums || oldArtists != newArtists { r.lists = LibraryLists.build(newAlbums, artistList: newArtists) }
        return r
    }
}

/// Network failures in a row (probes and page loads). Two make the app offline: one dropped request isn't.
struct FailureCount {
    private(set) var count = 0
    /// Counts one; true when that makes two or more in a row.
    mutating func fail() -> Bool { count += 1; return count >= 2 }
    mutating func reset() { count = 0 }
}

/// Tab bar sections: four library sections and search.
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

    /// Outline icon in the asset catalog; "-on" is the selected weight.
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

/// Now playing's long titles: one line that scrolls, or up to two lines in a smaller size.
enum NowPlayingTitle: String, CaseIterable {
    case scroll = "Scroll"
    case wrap = "Two lines"
}

/// The seek bar's right-hand time: what is left (-1:57) or the track's length (5:08).
enum NowPlayingTime: String, CaseIterable {
    case remaining = "Remaining"
    case total = "Total"
}
