import Foundation
import Observation

/// A mix with its tracklist, and what Coral does with it.
typealias Mix = Components.Schemas.MixDto

extension Components.Schemas.MixState {
    /// Coral looks for the tunes now, or will.
    var working: Bool { [.learning, .waiting, .searching].contains(self) }
}

extension Mix {
    /// The tunes with a name that Coral is sure of. A Maybe is never counted as known.
    var known: Int { tunes.count { !$0.unknown && !$0.maybe } }
    var maybe: Int { tunes.count { !$0.unknown && $0.maybe } }
    /// Coral looks for the tunes now, or will.
    var working: Bool { problem == nil && state.working }
}

/// What a search found. A Maybe is counted on its own.
struct MixFound: Equatable {
    var known = 0, maybe = 0, total = 0

    var text: String {
        known + maybe == 0 ? "No tracks found." : "\(known) of \(plural(total, "track")) found\(maybe > 0 ? ", \(maybe) maybe" : "")."
    }
}

/// What the button of a tracklist's notice does.
enum TracklistAction: Equatable {
    /// "Go to tracklist", after a search that ended on another page.
    case open(String)
    /// Undo for a hidden offer, a removed tracklist, and an edit: the lines before it, with the revision it left.
    case offerAgain([String]), makeAgain(String), putBack(Mix)

    var title: String { if case .open = self { "Go to tracklist" } else { "Undo" } }
}

/// The mixes' tracklists. The server makes and keeps them; the ones opened, played or downloaded are saved on the phone.
@MainActor @Observable
final class Tracklists {
    /// The loaded tracklists, by their mix's track.
    private(set) var mixes: [String: Mix] = [:]
    /// Every mix with a tracklist, as the server listed them. Empty on an older server.
    private(set) var listed: [String: Components.Schemas.MixSummaryDto] = [:]
    /// The long tracks Coral takes for a mix: their albums offer a tracklist.
    private(set) var suggested: Set<String> = []
    /// What the searches found that ended while Coral was open, until the user has seen it.
    private(set) var found: [String: MixFound] = [:]
    /// Why a tracklist couldn't load.
    private(set) var errors: [String: String] = [:]
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private let store: LibraryStore?
    /// Bumped by a change: a load that began before it asks again.
    @ObservationIgnored private var changes = 0
    /// One save after another: each starts from the revision the one before left.
    @ObservationIgnored private var saving: Task<Void, Never>?

    init(store: LibraryStore?) { self.store = store }

    func has(_ id: String) -> Bool { listed[id] != nil || mixes[id] != nil }

    /// What a track menu offers for a track that has none. The server takes tracks over 15 minutes.
    func canMake(_ track: Track) -> Bool { !has(track.id) && app?.mixes.has(track) != nil }

    /// The mix itself, also before its tracklist is there: it is a track in Mixes.
    func track(_ id: String) -> Track? { mixes[id].map { Track($0.track) } ?? app?.mixes.byId[id] }

    /// The launch's saved tracklists. One loaded since stays.
    func apply(saved: [String: Mix]) {
        mixes = saved.merging(mixes) { _, new in new }
        if let id = app?.player?.current?.track.id { tell(id) }
    }

    // MARK: Loading

    /// Which mixes have a tracklist, and how far a search is.
    func loadList() async {
        guard let app, let api = app.api else { return }
        do {
            let all = try await api.run { try await $0.mixes().ok.body.json }
            guard app.api === api else { return }
            let ended = all.mixes.filter { $0.state == .ready && listed[$0.trackId]?.state.working == true }.map(\.trackId)
            show(listed: all.mixes)
            if suggested != Set(all.suggested) { suggested = Set(all.suggested) }
            await keep()
            for id in ended { await searchEnded(id) }
        } catch {
            guard app.api === api else { return }
            Log.library.error("tracklists failed: \(error.localizedDescription, privacy: .public)")
            // An older server doesn't know the address.
            if case APIError.notFound = error { show(listed: []); suggested = [] }
        }
    }

    private func show(listed all: [Components.Schemas.MixSummaryDto]) {
        let new = Dictionary(all.map { ($0.trackId, $0) }, uniquingKeysWith: { a, _ in a })
        if new != listed { listed = new }
        for id in mixes.keys where new[id] == nil { remove(id) }
        for id in found.keys where new[id]?.state != .ready { found[id] = nil }
    }

    /// The album's card tells what was found, on any other page a notice. The mix's own page shows the tracks.
    private func searchEnded(_ id: String) async {
        if mixes[id]?.state != .ready { await load(id) }
        guard let nav = app?.nav, let mix = mixes[id], mix.state == .ready else { return }
        let page = nav.nowPlayingOpen || nav.accountOpen ? nil : nav.path.last
        guard page != .mix(id) else { return }
        found[id] = MixFound(known: mix.known, maybe: mix.maybe, total: mix.tunes.count)
        if page != .album(mix.track.album.id) { notice("Scan complete.", .open(id)) }
    }

    /// The user has seen what the searches found.
    func seen(_ ids: [String]) { for id in ids where found[id] != nil { found[id] = nil } }

    /// Loads what the phone needs by itself: the tracklists of the downloaded mixes and of the playing one.
    func keep() async {
        guard let app else { return }
        var wanted = Set(app.downloads.items.flatMap(\.entries).map(\.track.id))
        if let playing = app.player?.current?.track.id { wanted.insert(playing) }
        for (id, mix) in listed where wanted.contains(id) && mixes[id]?.state != mix.state { await load(id) }
    }

    /// Coral looks for the tunes of any mix.
    var searching: Bool { listed.values.contains { $0.state.working } }

    /// While Coral looks for tunes: the end of a search shows as a notice, and the playing mix gets its tracklist (`keep`).
    /// Every 10 s, or faster for a page that counts along. Runs until its task is cancelled or the searches ended.
    func follow(every: Duration = Poll.idleEvery) async {
        while searching {
            do { try await Task.sleep(for: every) } catch { return }
            await loadList()
        }
    }

    func load(_ id: String) async {
        guard let app, let api = app.api, !app.reachability.offline else { return }
        let before = changes
        if errors[id] != nil { errors[id] = nil }
        do {
            let mix = try await api.run(timeout: CoralAPI.firstLoadTimeout) { try await $0.mix(path: .init(trackId: id)).ok.body.json }
            guard app.api === api, !Task.isCancelled else { return }
            guard before == changes else { return await load(id) }
            show(mix)
        } catch {
            guard app.api === api, !Task.isCancelled else { return }
            Log.library.error("tracklist \(id, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
            if case APIError.notFound = error { remove(id) }
            errors[id] = error.localizedDescription
        }
    }

    /// The mix started to play, here or on another device: what is on the phone now, and the server's after it.
    func playing(_ id: String) -> MixTracklist? {
        if has(id) { Task { await load(id) } }
        return mixes[id].flatMap(MixTracklist.init)
    }

    private func show(_ mix: Mix) {
        let id = mix.track.id
        guard mixes[id] != mix else { return }
        mixes[id] = mix
        store?.send(.tracklist(mix))
        tell(id)
    }

    private func remove(_ id: String) {
        guard mixes.removeValue(forKey: id) != nil else { return }
        store?.send(.removeTracklist(id))
        tell(id)
    }

    /// The player follows the tracklist of what it plays.
    private func tell(_ id: String) { app?.player?.tracklistChanged(id, to: mixes[id].flatMap(MixTracklist.init)) }

    /// Sign out.
    func reset() {
        changes += 1
        mixes = [:]; listed = [:]; errors = [:]; suggested = []; found = [:]
        store?.send(.clearTracklists)
    }

    // MARK: Making

    /// Coral looks for the tunes. One mix opens its page, where the work shows.
    func make(_ ids: [String]) {
        change("Can’t make a tracklist. Try again.") { api in
            _ = try await api.run { try await $0.makeTracklists(body: .json(ids)).accepted }
        } done: { [self] in
            guard ids.count == 1 else { return notice("Finding the tracks in \(ids.count) mixes") }
            // The page has the mix to show, also when it wasn't in Mixes.
            await load(ids[0])
            open(ids[0])
        }
    }

    /// × on the offer.
    func hideOffer(_ ids: [String]) {
        change { api in
            for id in ids { _ = try await api.run { try await $0.removeTracklist(path: .init(trackId: id)).noContent } }
        } done: { [self] in notice("Hidden", .offerAgain(ids)) }
    }

    /// The server keeps the lines: Undo brings them back.
    func removeTracklist(_ mix: Mix) {
        let id = mix.track.id
        change { api in
            _ = try await api.run { try await $0.removeTracklist(path: .init(trackId: id)).noContent }
        } done: { [self] in
            app?.nav.stacks.values.forEach { $0.routes.removeAll { $0 == .mix(id) } }
            notice("Tracklist removed", .makeAgain(id), artwork: mix.track.album.artworks)
        }
    }

    /// A notice's button.
    func run(_ action: TracklistAction) {
        switch action {
        case .open(let id): open(id)
        case .offerAgain(let ids):
            change { api in for id in ids { _ = try await api.run { try await $0.offerAgain(path: .init(trackId: id)).noContent } } }
        case .makeAgain(let id):
            change { api in _ = try await api.run { try await $0.makeTracklists(body: .json([id])).accepted } }
        case .putBack(let mix): putBack(mix)
        }
    }

    func open(_ id: String) {
        guard let nav = app?.nav else { return }
        seen([id])
        nav.nowPlayingOpen = false
        if nav.path.last != .mix(id) { nav.path.append(.mix(id)) }
    }

    /// Changes which mixes have a tracklist, then loads the lists: a tracklist puts its track in Mixes.
    private func change(_ failure: String = "Couldn’t save the tracklist. Try again.", _ call: @escaping (CoralAPI) async throws -> Void,
                        done: @escaping () async -> Void = {}) {
        guard let app, let api = app.api, !explainOffline() else { return }
        Task {
            do {
                try await call(api)
                guard app.api === api else { return }
                changes += 1
                await loadList()
                await done()
                await app.mixes.load()
            } catch {
                guard app.api === api else { return }
                Log.library.error("tracklists not changed: \(error.localizedDescription, privacy: .public)")
                notice(failure)
            }
        }
    }

    // MARK: Changing

    /// "Maybe?" and "This is right".
    func confirm(_ tune: String, in id: String) { edit(tune, in: id) { $0.maybe = false } }

    /// Choose track: the tune is this one.
    func choose(_ track: Components.Schemas.TrackDto, for tune: String, in id: String) {
        edit(tune, in: id, saved: "Saved") { t in
            t.track = track; t.title = track.title; t.artist = nil; t.maybe = false
        }
    }

    /// The change shows at once, and goes back when the server refuses it. `saved`: the notice after it, with Undo.
    private func edit(_ tune: String, in id: String, saved text: String? = nil, _ change: @escaping (inout MixTune) -> Void) {
        guard let app, let api = app.api, !explainOffline(), let old = mixes[id]?.tunes.first(where: { $0.id == tune }) else { return }
        set(tune, in: id, change)
        let before = saving
        saving = Task {
            await before?.value
            guard app.api === api else { return }
            // An answer to the save before brought the old line back.
            set(tune, in: id, change)
            // A search or another device replaced the line meanwhile.
            guard let mix = mixes[id], mix.tunes.contains(where: { $0.id == tune }) else { return notice("The tracklist changed. Try again.") }
            do {
                let saved = try await save(mix, api)
                guard app.api === api else { return }
                changes += 1
                show(saved)
                guard let text else { return }
                var back = mix
                back.revision = saved.revision
                if let i = back.tunes.firstIndex(where: { $0.id == tune }) { back.tunes[i] = old }
                notice(text, .putBack(back), artwork: mix.track.album.artworks)
            } catch {
                guard app.api === api else { return }
                set(tune, in: id) { $0 = old }
                await notSaved(id, error)
            }
        }
    }

    /// Undo of an edit. It takes back only the list the edit left: a change made since, here or on another device, stays.
    private func putBack(_ mix: Mix) {
        guard let app, let api = app.api, !explainOffline() else { return }
        let before = saving
        saving = Task {
            await before?.value
            guard app.api === api else { return }
            do {
                let saved = try await save(mix, api, undo: true)
                guard app.api === api else { return }
                changes += 1
                show(saved)
            } catch {
                guard app.api === api else { return }
                await notSaved(mix.track.id, error, changed: "Couldn’t undo. The tracklist changed.")
            }
        }
    }

    private func save(_ mix: Mix, _ api: CoralAPI, undo: Bool = false) async throws -> Mix {
        try await api.run { try await $0.saveTunes(path: .init(trackId: mix.track.id), body: .json(.init(mix, undo: undo))).ok.body.json }
    }

    private func notSaved(_ id: String, _ error: Error, changed text: String = "The tracklist changed. Try again.") async {
        Log.library.error("tracklist not saved: \(error.localizedDescription, privacy: .public)")
        // Changed since on another device, or by a search.
        let changed = if case APIError.refused = error { true } else { false }
        notice(changed ? text : "Couldn’t save the tracklist. Try again.")
        if changed { await load(id) }
    }

    /// "Find tracks again", and Try again after a search that failed.
    func findAgain(_ id: String) async {
        guard let app, let api = app.api, !explainOffline() else { return }
        do {
            _ = try await api.run { try await $0.findTracksAgain(path: .init(trackId: id)).accepted }
        } catch {
            guard app.api === api else { return }
            Log.library.error("find again failed: \(error.localizedDescription, privacy: .public)")
            notice("Couldn’t save the tracklist. Try again.")
        }
    }

    /// Only on screen: the store gets what the server saved.
    private func set(_ tune: String, in id: String, _ change: (inout MixTune) -> Void) {
        guard let i = mixes[id]?.tunes.firstIndex(where: { $0.id == tune }), var line = mixes[id]?.tunes[i] else { return }
        change(&line)
        guard line != mixes[id]?.tunes[i] else { return }
        changes += 1
        mixes[id]?.tunes[i] = line
        tell(id)
    }

    private func notice(_ text: String, _ action: TracklistAction? = nil, artwork: Artwork? = nil) {
        app?.nav.queueNotice = QueueNotice(artwork: artwork, text: text, tracklist: action, cover: artwork != nil)
    }

    private func explainOffline() -> Bool {
        guard let app, app.reachability.offline else { return false }
        app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can change tracklists when you’re back online.")
        return true
    }

    #if DEBUG
    /// Previews and tests: a fixed tracklist, no server.
    func design(_ mix: Mix) { show(mix) }
    /// The album's cards: offers, searches and what they found.
    func design(suggested: Set<String> = [], listed: [Components.Schemas.MixSummaryDto] = [], found: [String: MixFound] = [:]) {
        show(listed: listed)
        self.suggested = suggested; self.found = found
    }
    #endif
}

private extension Components.Schemas.MixTunesUpdateDto {
    /// Every line as it is on the phone. Undo: the lines and `edited` as they were.
    init(_ mix: Mix, undo: Bool) {
        self.init(revision: mix.revision, undo: undo, edited: undo ? mix.edited : true, tunes: mix.tunes.map { t in
            .init(id: t.id, start: t.start, trackId: t.track?.id, artist: t.artist, title: t.title, maybe: t.maybe, over: t.over,
                  byUser: t.byUser, matches: t.matches.map(\.id))
        })
    }
}
