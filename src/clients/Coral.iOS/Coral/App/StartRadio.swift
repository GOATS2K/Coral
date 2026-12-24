import Foundation

extension AppModel {
    /// Start radio from a track menu (the shared track menu and Now playing's More options): replaces the queue with
    /// the track's radio. If it can't start, the queue stays and a notice says why; offline there is no request.
    func startRadio(_ track: Track, player: Player) {
        if reachability.offline {
            nav.toast = Toast(symbol: "icloud.slash", title: "You’re offline", detail: "You can start a radio when you’re back online.")
            return
        }
        let api = api
        Task {
            do { try await player.startRadio(track) } catch {
                // Signed out while it loaded: nothing to say on the sign-in page.
                guard self.api === api else { return }
                Log.ui.error("Start radio for \(track.title, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
                let none = if case APIError.notFound = error { true } else { false }
                nav.queueNotice = QueueNotice(artwork: catalog.artwork(track.album.id), text: none ? "No similar tracks yet" : "Can’t start radio. Try again.")
            }
        }
    }
}
