import Observation
import SwiftUI

/// The tracks in Mixes, longest first. The server has the rule and what the user changed; the list is saved on the phone.
@MainActor @Observable
final class Mixes {
    /// Nil: not loaded yet, or an older server without Mixes.
    private(set) var list: [Track]? { didSet { byId = Dictionary((list ?? []).map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a }) } }
    /// The list by id, made once when it changes: pages look a mix up in it.
    private(set) var byId: [String: Track] = [:]
    /// Why the last load failed.
    private(set) var error: String?
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored private let store: LibraryStore?
    /// Bumped by a change: a load that began before it asks again.
    @ObservationIgnored private var changes = 0

    init(store: LibraryStore?) { self.store = store }

    /// What a track menu offers: true "Remove from Mixes", false "Add to Mixes" (the server takes tracks over 15 minutes).
    func has(_ track: Track) -> Bool? {
        guard list != nil else { return nil }
        return byId[track.id] != nil ? true : track.durationInSeconds > 15 * 60 ? false : nil
    }

    /// The launch's saved list.
    func apply(saved: [Track]?) { list = saved }

    func load() async {
        guard let api = app?.api else { return }
        let before = changes
        error = nil
        do {
            var all: [Track] = [], total = 0
            repeat {
                let offset = Int32(all.count)
                let page = try await api.run { try await $0.mixTracks(query: .init(offset: offset, limit: 600)).ok.body.json }
                all += page.tracks.map { Track($0) }
                total = page.tracks.isEmpty ? 0 : Int(page.total)
            } while all.count < total
            guard before == changes else { return await load() }
            show(all)
        } catch {
            guard app?.api === api else { return }
            Log.library.error("mixes failed: \(error.localizedDescription, privacy: .public)")
            switch error {
            // An older server: it doesn't know the address, or reads "tracks" as a track's id.
            case APIError.notFound, APIError.refused: show(nil)
            default: break
            }
            self.error = error.localizedDescription
        }
    }

    func add(_ track: Track) {
        mark([track.id], true) { app, _ in
            app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: "Added to Mixes")
        }
    }

    /// `earlier`: what the notice on screen took off already, so its Undo brings all of them back.
    func remove(_ ids: [String], earlier: [String] = []) {
        mark(ids, false) { app, more in app.nav.mixNotice = MixNotice(removed: earlier + ids, more: more) }
    }

    func undo(_ n: MixNotice) {
        app?.nav.mixNotice = nil
        mark(n.removed, true) { _, _ in }
    }

    /// Sign out.
    func reset() {
        changes += 1
        list = nil
        // Also when the saved list is still on its way.
        store?.send(.mixes(nil))
    }

    /// Tells the server, then changes the list. `done` gets the other mixes of the removed tracks' albums.
    private func mark(_ ids: [String], _ isMix: Bool, done: @escaping (AppModel, [String]) -> Void) {
        guard let app, let api = app.api else { return }
        guard !app.reachability.offline else {
            app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can change Mixes when you’re back online.")
            return
        }
        Task {
            do {
                let answer = try await api.run { try await $0.markMixes(body: .json(.init(trackIds: ids, isMix: isMix))).ok.body.json }
                guard app.api === api else { return }
                changes += 1
                done(app, answer.more)
                // The server knows an added track's place.
                if isMix { await load() } else { show(list?.filter { !ids.contains($0.id) }) }
                // A tracklist goes and comes with its mix.
                await app.tracklists.loadList()
            } catch {
                guard app.api === api else { return }
                Log.library.error("mixes change failed: \(error.localizedDescription, privacy: .public)")
                app.nav.queueNotice = QueueNotice(text: "Can’t change Mixes. Try again.", cover: false)
            }
        }
    }

    private func show(_ new: [Track]?) {
        guard new != list else { return }
        withAnimation(Theme.ease) { list = new }
        store?.send(.mixes(new))
    }

    #if DEBUG
    /// Previews and shot cases: a fixed list, no server.
    func design(_ tracks: [Track]) { list = tracks }
    #endif
}

/// Tracks taken off Mixes. `more` are the album's other tracks still on the list.
struct MixNotice: Identifiable, Equatable {
    let id = UUID()
    let removed: [String]
    let more: [String]
}
