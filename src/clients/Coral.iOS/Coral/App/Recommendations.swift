import Foundation
import Observation

/// The tracks the user hid from recommendations (task 107's API). Every track menu reads it to show
/// "Don't recommend this track" or "Recommend this track again"; Settings shows the count and the list. The ids are
/// saved on the phone, so offline Shuffle leaves them out too.
@MainActor @Observable
final class Recommendations {
    private(set) var hidden: Set<String> = []
    /// Bumped after each change the server accepted: the Settings list reloads on it.
    private(set) var version = 0
    @ObservationIgnored weak var app: AppModel?
    @ObservationIgnored var store: LibraryStore?
    /// The saved list is replaced: by the server's, or by a sign-in or Sign out (it was another session's).
    @ObservationIgnored private var replaced = false

    func isHidden(_ id: String) -> Bool { hidden.contains(id) }

    /// After sign-in and when the server is back: the ids the server has.
    func load() async {
        guard let api = app?.api else { return }
        if let list = try? await api.run({ try await $0.excludedTracks().ok.body.json }) {
            // Signed out while it loaded: this is the old user's list.
            guard app?.api === api else { return }
            sync(Set(list.map(\.track.id)))
        }
    }

    /// The Settings list loaded the server's list: the count and the menus follow it (hidden or recommended again on
    /// another device). No version bump, so the list doesn't reload itself.
    func sync(_ ids: Set<String>) {
        // Assigned and saved only when it changed, so a refresh with the same list redraws and writes nothing.
        if hidden != ids || !replaced { store?.send(.hidden(ids)) }
        replaced = true
        if hidden != ids { hidden = ids }
    }

    /// The launch's saved list, unless it is replaced already.
    func apply(saved: Set<String>) { if !replaced, hidden != saved { hidden = saved } }

    /// Signing out or in as someone else.
    func reset() { hidden = []; replaced = true; version += 1; store?.send(.clearHidden) }

    /// Offline (#118's rule): says so and changes nothing. True when offline.
    func explainOffline() -> Bool {
        guard let app, app.reachability.offline else { return false }
        app.nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can change recommendations when you’re back online.")
        return true
    }

    /// "Don't recommend this track": the server first, then here; the track leaves More like this and autoplay.
    /// `notice`: post the hidden notice (not when it's an Undo).
    func hide(_ track: Track, player: Player?, notice: Bool = true) {
        if explainOffline() { return }
        Task {
            guard let api = app?.api else { return }
            do {
                _ = try await api.run { try await $0.excludeTrack(path: .init(trackId: track.id)).ok }
            } catch {
                Log.library.error("hide \(track.id, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
                return
            }
            guard app?.api === api else { return }
            changed(track.id, hidden: true)
            player?.dropRecommendation(track.id)
            if notice { post(track, text: "Hidden from recommendations", undoHides: false) }
        }
    }

    /// "Recommend this track again" / the list's Recommend again. A 404 means the server already doesn't hide
    /// it: the id goes here too (as #118 rules for desktop).
    func recommendAgain(_ track: Track, player: Player?, notice: Bool = true) {
        if explainOffline() { return }
        Task {
            guard let api = app?.api else { return }
            do {
                let out = try await api.run { try await $0.includeTrack(path: .init(trackId: track.id)) }
                if case .notFound = out { Log.library.info("recommend again \(track.id, privacy: .public): not hidden on the server") } else { _ = try out.ok }
            } catch APIError.notFound {
                // The session middleware turns a 404 into APIError.notFound before the generated client sees it.
                Log.library.info("recommend again \(track.id, privacy: .public): not hidden on the server")
            } catch {
                Log.library.error("recommend again \(track.id, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
                return
            }
            guard app?.api === api else { return }
            changed(track.id, hidden: false)
            if notice { post(track, text: "Recommended again", undoHides: true) }
        }
    }

    /// The notice's Undo.
    func undo(_ u: RecommendUndo, player: Player?) {
        if u.hides { hide(u.track, player: player, notice: false) } else { recommendAgain(u.track, player: player, notice: false) }
    }

    private func changed(_ id: String, hidden on: Bool) {
        if on { hidden.insert(id) } else { hidden.remove(id) }
        store?.send(.hide(id, on))
        version += 1
    }

    private func post(_ track: Track, text: String, undoHides: Bool) {
        guard let app else { return }
        app.nav.queueNotice = QueueNotice(artwork: app.catalog.artwork(track.album.id), text: text,
                                      undoRecommend: RecommendUndo(track: track, hides: undoHides))
    }
}

/// The hidden notice's Undo: hides the track again, or recommends it again.
struct RecommendUndo: Equatable {
    let track: Track
    let hides: Bool
}
