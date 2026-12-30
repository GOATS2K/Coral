import Foundation
import Observation

/// The Tracks page's list and the library's track count. The server sorts and finds (`GET /api/tracks/page`), and the
/// page loads 200 rows at a time. The downloaded tracks show until the server answers, when it doesn't, and offline.
@MainActor @Observable
final class LibraryTracks {
    static let pageSize = 200
    /// The next page is asked for this many rows before the end.
    static let ahead = 100

    /// What the page shows. The rows of the last query stay until the next one's are here.
    private(set) var list: TrackList?
    /// How many tracks the library has. Nil until the server has said it.
    private(set) var total: Int?
    /// The server didn't answer the last query.
    private(set) var tracksError: String?
    private(set) var loadingMore = false
    /// The keys, the tempo and the track the list starts from. It stays while the user goes to other pages.
    var filter = MixFilter()
    /// The server can filter by key and BPM and start from a track. Older ones can't: the page shows none of it.
    private(set) var canFilter = false
    @ObservationIgnored weak var app: AppModel?
    /// The query asked for last.
    @ObservationIgnored private var asked: TrackQuery?
    /// Each query's number. An answer writes only while its number is the latest, so an older one changes nothing.
    @ObservationIgnored private var number = 0
    /// The lists with no Find text, by sort, as far as they were loaded: clearing the text shows them at once.
    @ObservationIgnored private var whole: [String: TrackList] = [:]
    /// The library's count changed: the lists load again when the page asks for one.
    @ObservationIgnored private var stale = false
    /// More rows were wanted and didn't come (offline, or the request failed).
    @ObservationIgnored private var wantsMore = false
    #if DEBUG
    @ObservationIgnored private var designed: [Track]?
    @ObservationIgnored private var designedTotal: Int?
    #endif

    /// Changes when a download lands or goes. Reading it in `body` follows the downloads.
    var downloadedVersion: Int {
        guard let downloads = app?.downloads else { return 0 }
        _ = downloads.localTracks
        return downloads.localGeneration
    }

    /// Shows the list for `query`. The page's task calls it, so new text cancels the wait for the old.
    func show(_ query: TrackQuery) async {
        #if DEBUG
        if let designed, canFilter { list = TrackList(query: query, page: designed, total: designedTotal ?? designed.count); return }
        if let designed { list = TrackList(downloaded: designed, query: query, places: app?.modifiedOrder.places ?? [:]); return }
        #endif
        guard let app else { return }
        let before = asked
        asked = query
        if let list, list.query == query, list.source == .server, !stale, !outdated(list) {
            // Back to the list on screen: whatever was asked in between is dropped.
            if before != query { number += 1; loadingMore = false }
            tracksError = nil
            return
        }
        number += 1
        loadingMore = false
        let n = number
        if !query.find.isEmpty, query.find != before?.find {
            // Typing: ask after a short pause.
            try? await Task.sleep(for: .milliseconds(250))
            guard !Task.isCancelled, n == number else { return }
        }
        let onPhone = !app.downloads.localTracks.isEmpty
        if app.reachability.offline, onPhone { return await showDownloaded(query, n) }
        if stale { whole = [:] } else if query.find.isEmpty, let kept = whole[query.sort], !outdated(kept) { return set(kept) }
        if list?.source != .server, onPhone { await showDownloaded(query, n) }
        guard n == number, let api = app.api else { return }
        let mark = app.catalog.albumOrder.datesMark
        do {
            let page = try await api.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.page(query, offset: 0, limit: Self.pageSize) }
            guard n == number else { return }
            stale = false
            if query.find.isEmpty { total = Int(page.total) }
            set(TrackList(query: query, page: page.tracks, total: Int(page.total), datesMark: mark))
        } catch {
            // Cancelled: the page went away or asks for something else.
            guard !Task.isCancelled, n == number else { return }
            Log.library.error("tracks failed: \(error.localizedDescription, privacy: .public)")
            if app.downloads.localTracks.isEmpty { keep(); list = nil } else { await showDownloaded(query, n) }
            guard n == number else { return }
            tracksError = error.localizedDescription
        }
    }

    /// Recently modified from before a file changed: it loads again when the page asks for it.
    private func outdated(_ list: TrackList) -> Bool {
        list.query.sort == TrackQuery.modified && list.datesMark != app?.catalog.albumOrder.datesMark
    }

    /// Try again, and the network or the server came back: the list again if the server's isn't on screen, else the rows that didn't come.
    func resume() async {
        guard let asked else { return }
        if tracksError != nil || list?.source != .server { await show(asked) } else if wantsMore { more() }
    }

    /// A download landed or went while the downloaded tracks are on screen (or nothing is).
    func downloadsChanged() async {
        guard let asked, list?.source != .server, list != nil || app?.downloads.localTracks.isEmpty == false else { return }
        await showDownloaded(asked, number)
    }

    /// The next rows of the server's list.
    func more() {
        guard let list, list.hasMore, !loadingMore, let app, let api = app.api else { return }
        guard !app.reachability.offline else { wantsMore = true; return }
        loadingMore = true
        wantsMore = false
        let n = number, query = list.query, offset = list.fetched
        Task {
            let page: Components.Schemas.TrackPageDto?
            do { page = try await api.run { try await $0.page(query, offset: offset, limit: Self.pageSize) } } catch {
                Log.library.error("more tracks failed: \(error.localizedDescription, privacy: .public)")
                page = nil
            }
            guard n == number else { return }
            loadingMore = false
            if let page { self.list?.append(page.tracks, total: Int(page.total)) } else { wantsMore = true }
        }
    }

    /// The library's count, for the Playlists tab. A new count makes the page load its list again.
    func loadTotal() async {
        #if DEBUG
        if designed != nil { return }
        #endif
        guard let app, let api = app.api, !app.reachability.offline else { return }
        do {
            let count = Int(try await api.run { try await $0.page(.init(), offset: 0, limit: 1) }.total)
            guard app.api === api else { return }
            if let total, total != count { stale = true }
            if total != count { total = count }
        } catch {
            Log.library.error("track count failed: \(error.localizedDescription, privacy: .public)")
        }
    }

    /// The downloaded tracks for `query`, sorted off the main thread.
    func downloaded(_ query: TrackQuery) async -> TrackList {
        let all = app?.downloads.localTracks ?? [], places = app?.modifiedOrder.places ?? [:]
        return await Task.detached(priority: .userInitiated) { TrackList(downloaded: all, query: query, places: places) }.value
    }

    private func showDownloaded(_ query: TrackQuery, _ n: Int) async {
        let local = await downloaded(query)
        // The server's answer for this query can have come first.
        guard n == number, list?.query != query || list?.source != .server else { return }
        set(local)
    }

    private func set(_ new: TrackList) {
        keep()
        list = new
        wantsMore = false
        if tracksError != nil { tracksError = nil }
    }

    /// Keeps the list on screen for later, when it is the server's with no Find text.
    private func keep() {
        if let list, list.source == .server, list.query.find.isEmpty { whole[list.query.sort] = list }
    }

    func reset() {
        number += 1
        list = nil; total = nil; tracksError = nil; loadingMore = false
        filter = MixFilter(); canFilter = false
        asked = nil; whole = [:]; stale = false; wantsMore = false
    }

    #if DEBUG
    /// Previews and shot cases: a fixed track list, no server.
    func design(tracks: [Track]) { designed = tracks; total = tracks.count }

    /// The same for the filters: the first of `total` matches, in the order they show in.
    func design(tracks: [Track], total: Int, filter: MixFilter) {
        design(tracks: tracks)
        designedTotal = total
        self.filter = filter
        canFilter = true
    }
    #endif
}

extension Client {
    /// Rows `offset` and on of the Tracks list for `query`, with its total.
    func page(_ query: TrackQuery, offset: Int, limit: Int) async throws -> Components.Schemas.TrackPageDto {
        try await trackPage(query: .init(sort: query.serverSort, find: query.find.isEmpty ? nil : query.find,
                                         offset: Int32(offset), limit: Int32(limit))).ok.body.json
    }
}
