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

/// The mixes' tracklists. The server makes and keeps them; the ones opened, played or downloaded are saved on the phone.
@MainActor @Observable
final class Tracklists {
    /// The loaded tracklists, by their mix's track.
    private(set) var mixes: [String: Mix] = [:]
    /// Every mix with a tracklist, as the server listed them. Empty on an older server.
    private(set) var listed: [String: Components.Schemas.MixSummaryDto] = [:]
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

    /// The mix itself, also before its tracklist is there: it is a track in Mixes.
    func track(_ id: String) -> Track? { mixes[id].map { Track($0.track) } ?? app?.mixes.list?.first { $0.id == id } }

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
            let all = try await api.run { try await $0.mixes().ok.body.json.mixes }
            guard app.api === api else { return }
            show(listed: all)
            await keep()
        } catch {
            guard app.api === api else { return }
            Log.library.error("tracklists failed: \(error.localizedDescription, privacy: .public)")
            // An older server doesn't know the address.
            if case APIError.notFound = error { show(listed: []) }
        }
    }

    private func show(listed all: [Components.Schemas.MixSummaryDto]) {
        let new = Dictionary(all.map { ($0.trackId, $0) }, uniquingKeysWith: { a, _ in a })
        if new != listed { listed = new }
        for id in mixes.keys where new[id] == nil { remove(id) }
    }

    /// Loads what the phone needs by itself: the tracklists of the downloaded mixes and of the playing one.
    func keep() async {
        guard let app else { return }
        var wanted = Set(app.downloads.items.flatMap(\.entries).map(\.track.id))
        if let playing = app.player?.current?.track.id { wanted.insert(playing) }
        for (id, mix) in listed where wanted.contains(id) && mixes[id]?.state != mix.state { await load(id) }
    }

    /// Coral looks for this mix's tunes, as far as the phone knows.
    func working(_ id: String) -> Bool { mixes[id]?.working ?? (listed[id]?.state.working == true) }

    /// The playing mix while Coral looks for its tunes: its tracklist comes to the player when the search ends (`keep`).
    /// Every 10 s, as nothing on screen counts along. Runs until its task is cancelled or the search ended.
    func followPlaying(_ id: String, every: Duration = Poll.idleEvery) async {
        while working(id) {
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
        mixes = [:]; listed = [:]; errors = [:]
        store?.send(.clearTracklists)
    }

    // MARK: Changing

    /// "Maybe?" and "This is right": the change shows at once, and goes back when the server refuses it.
    func confirm(_ tune: String, in id: String) {
        guard let app, let api = app.api, !explainOffline() else { return }
        set(tune, in: id, maybe: false)
        let before = saving
        saving = Task {
            await before?.value
            guard app.api === api else { return }
            // An answer to the save before brought the Maybe back.
            set(tune, in: id, maybe: false)
            guard let mix = mixes[id] else { return }
            do {
                let saved = try await api.run { try await $0.saveTunes(path: .init(trackId: id), body: .json(.init(mix))).ok.body.json }
                guard app.api === api else { return }
                changes += 1
                show(saved)
            } catch {
                guard app.api === api else { return }
                Log.library.error("tracklist not saved: \(error.localizedDescription, privacy: .public)")
                set(tune, in: id, maybe: true)
                // Changed since on another device, or by a search.
                let changed = if case APIError.refused = error { true } else { false }
                notice(changed ? "The tracklist changed. Try again." : "Couldn’t save the tracklist. Try again.")
                if changed { await load(id) }
            }
        }
    }

    /// Try again after a search that failed.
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
    private func set(_ tune: String, in id: String, maybe: Bool) {
        guard let i = mixes[id]?.tunes.firstIndex(where: { $0.id == tune }), mixes[id]?.tunes[i].maybe != maybe else { return }
        changes += 1
        mixes[id]?.tunes[i].maybe = maybe
        tell(id)
    }

    private func notice(_ text: String) { app?.nav.queueNotice = QueueNotice(text: text, cover: false) }

    private func explainOffline() -> Bool {
        guard let app, app.reachability.offline else { return false }
        app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can change tracklists when you’re back online.")
        return true
    }

    #if DEBUG
    /// Previews and tests: a fixed tracklist, no server.
    func design(_ mix: Mix) { show(mix) }
    #endif
}

private extension Components.Schemas.MixTunesUpdateDto {
    /// Every line as it is on the phone.
    init(_ mix: Mix) {
        self.init(revision: mix.revision, undo: false, edited: true, tunes: mix.tunes.map { t in
            .init(id: t.id, start: t.start, trackId: t.track?.id, artist: t.artist, title: t.title, maybe: t.maybe, over: t.over,
                  byUser: t.byUser, matches: t.matches.map(\.id))
        })
    }
}
