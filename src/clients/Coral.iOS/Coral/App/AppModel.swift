import Foundation
import Observation
import OpenAPIRuntime
import SwiftUI

@MainActor @Observable
final class AppModel {
    private(set) var api: CoralAPI? { didSet { if api != nil { reachability.watchServer() } else { reachability.stopWatching() } } }

    /// The session signed in now. Nil: signed out.
    @ObservationIgnored private(set) var session: SignedInSession?
    /// How sessions send their requests (tests give a fake). Nil: `CoralAPI`'s own.
    @ObservationIgnored private let transport: (any ClientTransport)?
    /// Leaves Play on at sign-out.
    @ObservationIgnored weak var remote: RemoteControl?

    /// Downloads ask whether music or Play on keeps Coral running (`DownloadsAwake`).
    @ObservationIgnored weak var player: Player?

    /// The server's host name, for "Can't reach coral.home".
    var serverHost: String { api?.base.host() ?? server }
    private(set) var username = UserDefaults.standard.string(forKey: "username") ?? ""
    private(set) var server = UserDefaults.standard.string(forKey: "server") ?? ""

    /// The library's albums and artists as the app lists them.
    let catalog: Catalog
    // CoralTests and the shot cases read these.
    var albums: [Album] { catalog.albums }
    var albumsById: [String: Album] { catalog.albumsById }
    var artists: [LibraryArtist] { catalog.artists }
    var artistIndex: ArtistIndex { catalog.artistIndex }
    var albumOrder: AlbumOrder { catalog.albumOrder }
    var libraryError: String? { catalog.libraryError }
    typealias LibraryAnswer = Catalog.LibraryAnswer
    @discardableResult
    func loadLibrary(fetch: @escaping @Sendable () async throws -> LibraryAnswer) async -> Bool { await catalog.loadLibrary(fetch: fetch) }
    func artistCover(_ artistId: String) -> Artwork? { catalog.artistCover(artistId) }
    #if DEBUG
    func design(artists: [LibraryArtist]) { catalog.design(artists: artists) }
    func design(albums: [Album]) { catalog.design(albums: albums) }
    func design(role: Components.Schemas.UserRole) { self.role = role }
    func design(username: String) { self.username = username }
    #endif

    /// What is on screen: the tab, the stacks, and the sheets and notices over everything.
    let nav = Navigation()
    // CoralTests read these.
    var tab: Section { get { nav.tab } set { nav.tab = newValue } }
    var stacks: [Section: TabPath] { nav.stacks }
    var path: [Route] { get { nav.path } set { nav.path = newValue } }

    /// Whether the server can be reached, and whether the phone is on mobile data.
    let reachability = Reachability()
    // CoralTests read these.
    var offline: Bool { reachability.offline }
    var networkReturned: Int { reachability.networkReturned }
    func countRequestFailure() { reachability.countRequestFailure() }
    func networkPath(up: Bool, mobile: Bool) async { await reachability.networkPath(up: up, mobile: mobile) }
    func reachable() { reachability.reachable() }
    nonisolated static func networkFailure(_ error: any Error) -> String? { Reachability.networkFailure(error) }

    /// The settings kept in UserDefaults.
    let settings = AppSettings()

    /// Albums kept on this phone.
    let downloads: Downloads
    let favourites = Favourites()
    /// The tracks hidden from recommendations.
    let recommendations = Recommendations()
    /// Home's card while the first sound analysis runs (admins).
    let analysisNotice = AnalysisNotice()
    let playlists: Playlists
    /// The Tracks page's list and the library's count, loaded when first needed.
    let library = LibraryTracks()
    /// The Library tab's Mixes.
    let mixes: Mixes
    let tracklists: Tracklists
    /// Recently modified for the downloaded tracks, offline.
    let modifiedOrder: ModifiedOrder
    /// The server's scans, for a library that is empty or fills up.
    @ObservationIgnored private(set) lazy var firstScan = FirstScan(
        isEmpty: { [weak self] in self?.catalog.albums.isEmpty ?? true },
        read: { [weak self] in try await self?.readScans() ?? .init() },
        // In a task of its own: a load goes on when its page closes.
        load: { [weak self] in await Task { await self?.loadLibrary() ?? false }.value })
    /// Shuffle, Play and a row on the Tracks page.
    let trackShuffle = TrackShuffle()
    /// Play and Shuffle for a label, genre or year.
    let groupPlay = GroupPlay()
    /// The downloaded music shown while offline, and the saved album list and details it's built from.
    let offlineLibrary: OfflineLibrary
    /// Where the history, album details, lists and playlists are saved (nil: nothing is loaded or saved).
    @ObservationIgnored let store: LibraryStore?
    /// The saved library is on screen. Until then, signed in, the root draws only the background, so an empty
    /// Home never flashes before it.
    private(set) var restored = false
    var quality: StreamQuality { reachability.onMobile ? settings.mobileQuality : settings.wifiQuality }
    /// The signed-in user's role on the server, once known (Settings shows the Server section to admins).
    private(set) var role: Components.Schemas.UserRole?

    /// What was played on this phone, and Home's lists from it.
    let listening: Listening
    /// The plays the server doesn't have yet. Another account gets a list of its own.
    @ObservationIgnored private(set) var unsent: UnsentPlays
    /// Brings the history back from the server after sign-in.
    @ObservationIgnored private let listeningRestore = ListeningRestore()
    @ObservationIgnored private var historyClears = 0

    /// Whose data is on the phone.
    var account: PhoneAccount { downloads.account }

    /// The title a page shows in its navigation bar, and that the page above it carries on its back button (HIG).
    func title(_ r: Route) -> String {
        switch r {
        case .album(let id): catalog.albumsById[id]?.name ?? "Album"
        case .artist(_, let name): name
        case .discography: "Discography"
        case .playlist: "Favourites"
        case .mix(let id): tracklists.track(id)?.title ?? "Tracklist"
        case .tracks: "Tracks"
        case .recentlyPlayed: "Recently played"
        case .recentlyAdded: "Recently added"
        case .userPlaylist(let id): playlists.list?.first { $0.id == id }?.name ?? "Playlist"
        case .albums: "Albums"
        case .artists: "Artists"
        case .mixes: "Mixes"
        case .labels: "Labels"
        case .genres: "Genres"
        case .years: "Years"
        case .downloaded: "Downloads"
        case .group(_, let name): name
        }
    }

    /// The back button's label on `r` in `section`'s stack: the page underneath it, or the tab's own title.
    func backTitle(_ r: Route, in section: Section) -> String {
        let path = nav.stacks[section]!.routes
        guard let i = path.lastIndex(of: r), i > 0 else { return (section == .search ? nav.lastTab : section).title }
        return title(path[i - 1])
    }

    /// `downloads`: tests give their own, in a temporary folder. `transport`: given here, as a saved session starts in init.
    init(store: LibraryStore? = .app, downloads: Downloads? = nil, transport: (any ClientTransport)? = nil) {
        #if DEBUG
        FakeStores.writeIfAsked()
        #endif
        self.store = store
        self.transport = transport
        self.downloads = downloads ?? Downloads(transport: DownloadSession.claim())
        listening = Listening(store: store)
        unsent = UnsentPlays(store: store)
        catalog = Catalog(listening: listening, store: store)
        playlists = Playlists(store: store)
        offlineLibrary = OfflineLibrary(store: store)
        mixes = Mixes(store: store)
        tracklists = Tracklists(store: store)
        modifiedOrder = ModifiedOrder(store: store)
        // After the -uitest-reset clear below is sent, and on every way out of init.
        defer { restore() }
        self.downloads.app = self
        settings.downloadOnMobileChanged = { [weak self] in self?.downloads.mobileChanged() }
        reachability.api = { [weak self] in self?.api }
        reachability.backAgain = { [weak self] in
            guard let self else { return }
            sendPlays()
            await playlists.load(); await loadLibrary()
        }
        reachability.mobileChanged = { [weak self] in self?.downloads.run() }
        // With a fake server the phone's real network says nothing: a late update would undo a test's `networkPath`.
        if transport == nil { reachability.startMonitor() }
        favourites.app = self
        recommendations.app = self
        recommendations.store = store
        analysisNotice.app = self
        playlists.app = self
        library.app = self
        mixes.app = self
        tracklists.app = self
        modifiedOrder.app = self
        trackShuffle.app = self
        groupPlay.app = self
        offlineLibrary.app = self
        listeningRestore.app = self
        #if DEBUG
        if CommandLine.arguments.contains("-uitest-reset") {
            Keychain.set(nil, for: "token")
            UserDefaults.standard.removeObject(forKey: "server")
            UserDefaults.standard.removeObject(forKey: "username")
            UserDefaults.standard.removeObject(forKey: "localSignIn")
            account.forget()
            // Every test starts with Downloaded only off online, and on offline.
            for k in ["albumsDownloadedOnly", "artistsDownloadedOnly", "playlistsDownloadedOnly", "searchDownloadedOnly"] {
                UserDefaults.standard.removeObject(forKey: k)
                UserDefaults.standard.removeObject(forKey: k + "Offline")
            }
            // Every test starts with Home's analysis card neither shown nor closed.
            for k in UserDefaults.standard.dictionaryRepresentation().keys where k.hasPrefix("analysisNotice") {
                UserDefaults.standard.removeObject(forKey: k)
            }
            nav.reset()   // Library opens on its overview
            server = ""; username = ""
            clearHistory()
            // The tests start with no history, also after a sign-in.
            account.mark(historyMissing: false)
            // Every test starts with nothing on the phone; the tests that need a download make their own.
            self.downloads.removeAll()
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
            self.downloads.resume()
            // The saved list is only a stand-in: fetch the server's now, or albums the server has since regrouped or
            // removed keep stale ids and their covers break (the saved list stays if the server can't be reached).
            Task { await loadLibrary() }
        }
    }

    /// Loads the saved library off the main thread and shows it in one step: the history first (the album order
    /// reads it), then the album and artist lists (signed in only, as before), the details and the playlists.
    private func restore() {
        // Coral closed right after Sign out: the history goes before it is loaded.
        if account.clearingHistory { clearHistory() }
        guard let store else { restored = true; return }
        // A sign-out during the load deletes these rows: the old account's lists and playlists are then not shown or
        // kept as the next sign-in's base. The history and the unsent plays stay after a 401, so they have their own check.
        let generation = catalog.libraryGeneration, clears = listening.clears
        catalog.restoring = Task {
            let l = await store.load()
            if clears == listening.clears {
                listening.apply(l.history)
                unsent.apply(l.unsent)
                sendPlays()
            }
            await catalog.restore(albums: l.albums, artists: l.artists, signedIn: api != nil, generation: generation)
            if generation == catalog.libraryGeneration {
                offlineLibrary.apply(details: l.details, pinned: l.pinned)
                playlists.apply(list: l.playlists, favourites: l.favourites, details: l.playlistDetails)
                recommendations.apply(saved: l.hidden)
                mixes.apply(saved: l.mixes)
                tracklists.apply(saved: l.tracklists)
                modifiedOrder.apply(saved: l.modifiedPlaces, mark: l.modifiedMark)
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

    /// Starts a session and returns its client.
    private func makeAPI(_ url: URL, _ token: String) -> CoralAPI {
        let new = SignedInSession(app: self)
        session = new
        return new.api(url, token: token, refreshToken: Keychain.get("refreshToken"), transport: transport)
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
        try start(res, at: url, local: local)
    }

    /// Starts the session the server gave. Internal for CoralTests.
    func start(_ res: LoginResponse, at url: URL, local: Bool) throws {
        let defaults = UserDefaults.standard
        guard let token = res.accessToken else { throw APIError.server("Couldn’t sign in. Try again.") }
        // Before anything of the new session: what a 401 left here can belong to another account.
        let lastName = defaults.string(forKey: "username") ?? ""
        if account.isOther(id: res.user.id, name: res.user.username, lastName: lastName) {
            AuthLog.add("another account: deleting the earlier one's data")
            downloads.removeAll()
            clearHistory()
        } else if account.userId == nil, lastName.isEmpty {
            // The first sign-in on this phone.
            account.mark(historyMissing: true)
        }
        account.save(res.user.id)
        recommendations.reset()
        Keychain.set(token, for: "token")
        Keychain.set(res.refreshToken, for: "refreshToken")
        defaults.set(url.absoluteString, forKey: "server")
        defaults.set(res.user.username, forKey: "username")
        // After a local sign-in the sign-in screen leaves the username empty, so local sign-in works again.
        defaults.set(local, forKey: "localSignIn")
        defaults.set(res.deviceId, forKey: "deviceId")
        self.server = url.absoluteString
        self.username = res.user.username
        api = makeAPI(url, token)
        sendPlays()
        downloads.resume()
    }

    /// Sign out in Settings: ends the session, and deletes the downloads and the listening history.
    func signOut() { endSession(deletingData: true) }

    /// The server ended the session (a 401). The downloads and the history stay for the same account; another one that
    /// signs in deletes them (`start`).
    func sessionEnded() { endSession(deletingData: false) }

    /// The account's history goes, here and in the store: what was played, the recent searches, and the plays the server
    /// doesn't have yet (Sign out still tries to send those). The mark stays until the rows are gone.
    private func clearHistory() {
        account.mark(clearingHistory: true)
        account.mark(historyMissing: true)
        unsent.detach()
        unsent = UnsentPlays(store: store)
        listening.clear()
        catalog.historyChanged()
        RecentSearches.clear()
        historyClears += 1
        let this = historyClears
        Task {
            _ = await store?.flush()
            if this == historyClears { account.mark(clearingHistory: false) }
        }
    }

    /// Sends what the server doesn't have yet.
    private func sendPlays() {
        guard let api else { return }
        Task { [unsent] in await unsent.send(api) }
    }

    /// The app is signed out when this returns. What was heard is sent after it, before the server's session ends;
    /// nobody waits for that, so a server that never answers changes nothing here.
    private func endSession(deletingData: Bool) {
        guard let api else { return }
        AuthLog.add("sign out")
        session = nil
        // Play on first: its last report has the queue and the position.
        remote?.leave()
        let reports = player?.signedOut()
        let jobs = deletingData ? downloads.deleteAll() : nil
        // This account's unsent plays: Sign out sends them below. After a 401 they wait for the next sign-in.
        let left = deletingData ? unsent : nil
        listeningRestore.stop()
        if deletingData { clearHistory() }
        favourites.reset()
        recommendations.reset()
        analysisNotice.reset()
        library.reset()
        firstScan.reset()
        Task {
            await BackgroundWork.run("sign out") {
                await reports?.value
                await left?.send(api)
                for job in jobs?.making ?? [] { await job.value }
                await withTaskGroup(of: Void.self) { group in
                    for job in jobs?.ids ?? [] {
                        group.addTask { _ = try? await api.run { try await $0.cancelSyncJob(path: .init(syncJobId: job)) } }
                    }
                }
                _ = try? await api.run { try await $0.logout() }
            }
        }
        Keychain.set(nil, for: "token")
        Keychain.set(nil, for: "refreshToken")
        self.api = nil
        role = nil
        forgetLibrary()
        nav.reset()
    }

    /// Sign out's part for the saved library: the lists, album details and playlists go, in memory and in the store,
    /// and a load or restore still running writes nothing (internal for CoralTests).
    func forgetLibrary() {
        playlists.reset()
        offlineLibrary.reset()
        mixes.reset()
        tracklists.reset()
        modifiedOrder.reset()
        catalog.forget()
    }

    /// Offline-first loading: shows `local` at once, then asks the server for at most `firstLoadTimeout`.
    /// A timeout or network failure counts toward offline (CoralAPI's onUnreachable).
    func loadFirst<V: Sendable>(_ loader: LocalFirst<V>, local: V?, _ call: @escaping @Sendable (Client) async throws -> V) async {
        guard let api, !reachability.offline else { return loader.show(local: local) }
        let t = CoralAPI.firstLoadTimeout
        // The call's own limit fires first and reports the failure; the loader's is a backstop.
        await loader.load(local: local, timeout: t + 1) { try await api.run(timeout: t, call) }
    }

    /// Loads the user's role once.
    private func loadRole(_ api: CoralAPI) async throws {
        guard role == nil else { return }
        let user = try await api.run { try await $0.getCurrentUser().ok.body.json }
        // Signed out while it loaded: this is the old user.
        guard self.api === api else { return }
        role = user.role
        // An app updated from a version that didn't save it.
        if account.userId == nil { account.save(user.id) }
    }

    /// `FirstScan`'s read. Only admins may ask about held folders, so it needs the role.
    private func readScans() async throws -> FirstScan.Answer {
        guard let api else { return .init() }
        try await loadRole(api)
        let scans = try await api.run { try await $0.getActiveScans().ok.body.json }
        guard role == .admin else { return .init(scans: scans) }
        let folders = try await api.run { try await $0.getMusicFolders().ok.body.json }
        return .init(scans: scans, held: folders.contains { $0.scanHeld == true })
    }

    /// True when the library loaded.
    @discardableResult
    func loadLibrary() async -> Bool {
        guard let api, !catalog.loading else { return false }
        try? await loadRole(api)
        guard self.api === api else { return false }
        let loaded = await catalog.loadLibrary {
            let all = try await api.run { try await $0.allAlbums().ok.body.json }
            // Every artist the server lists, with release counts and artwork. A server without it
            // (or a failed call) keeps the last list, or the album artists.
            let list = try? await api.run { try await $0.artists(query: .init(limit: 100_000)).ok.body.json.data }
            return .init(albums: all, artists: list)
        }
        // As before: only after a load that reached the server, so offline sends nothing that's sure to fail.
        guard loaded else { return false }
        Task { await offlineLibrary.sync() }
        Task { await recommendations.load() }
        Task { await mixes.load() }
        Task { await tracklists.loadList() }
        Task { await modifiedOrder.refresh() }
        listeningRestore.run()
        return true
    }

    // Offline, everything stays listed; what has no files on the phone is greyed (.4) and doesn't play.

    func greyed(album id: String) -> Bool { reachability.offline && !downloads.hasAlbum(id) }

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
        guard reachability.offline else { return false }
        nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can download music when you’re back online.")
        return true
    }

    /// A tap on a greyed track says why it doesn't play. True when it was greyed.
    func explainGreyed(_ t: Track) -> Bool {
        guard greyed(track: t.id) else { return false }
        nav.toast = Toast(symbol: "icloud.slash", title: t.title, detail: "It’ll play when you’re back online.", suffix: " isn’t downloaded")
        return true
    }
    func greyed(track id: String) -> Bool { reachability.offline && !hasFiles(track: id) }
    /// A label, genre or year with nothing on the phone.
    func greyed(group key: GroupKey) -> Bool { reachability.offline && !catalog.facets.onPhone(downloads.localAlbums).contains(key) }
    func greyed(artist id: String) -> Bool { reachability.offline && !hasFiles(artist: id) }
}

