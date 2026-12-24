import Foundation

/// A play the server doesn't have yet: its request (with the play's id and start time) and the seconds heard.
struct UnsentPlay: Sendable, Equatable {
    var request: Components.Schemas.LogPlayRequest
    var seconds = 0
    var id: String { request.id ?? "" }
}

/// One account's plays that couldn't be sent: heard offline, or the server gave an error. They are rows in the app
/// database and are sent when the server answers again. `AppModel` gives the next account a list of its own.
@MainActor
final class UnsentPlays {
    /// Oldest first.
    private(set) var plays: [UnsentPlay] = []
    private var store: LibraryStore?
    /// The last `send`; the next one waits for it.
    private var sending: Task<Void, Never>?

    init(store: LibraryStore?) { self.store = store }

    /// What was saved, at launch. Plays since launch come after it.
    func apply(_ saved: [UnsentPlay]) {
        let have = Set(plays.map(\.id))
        plays = saved.filter { !have.contains($0.id) } + plays
    }

    /// The account left the phone: from now on the plays are only in memory, until `send` has tried them.
    func detach() { store = nil }

    /// Whether a play that failed with `error` is kept. The server refused the others for good.
    nonisolated static func keeps(_ error: any Error) -> Bool {
        switch error as? APIError {
        case .notFound, .refused: false
        default: true
        }
    }

    func contains(_ id: String) -> Bool { plays.contains { $0.id == id } }

    func add(_ p: UnsentPlay) {
        guard !contains(p.id) else { return heard(p.id, p.seconds) }
        plays.append(p)
        store?.send(.unsent(p))
    }

    /// More was heard of a play in the list.
    func heard(_ id: String, _ seconds: Int) {
        guard let i = plays.firstIndex(where: { $0.id == id }), seconds > plays[i].seconds else { return }
        plays[i].seconds = seconds
        store?.send(.unsent(plays[i]))
    }

    /// Sends every play, oldest first, and stops at the first one the server doesn't answer. The server knows a play by
    /// its id, so one it already has changes nothing.
    func send(_ api: CoralAPI) async {
        let before = sending
        let work = Task {
            await before?.value
            await sendAll(api)
        }
        sending = work
        await withTaskCancellationHandler { await work.value } onCancel: { work.cancel() }
    }

    private func sendAll(_ api: CoralAPI) async {
        while let p = plays.first, !Task.isCancelled {
            do {
                _ = try await api.run { try await $0.logPlay(body: .json(p.request)).noContent }
                if p.seconds > 0 {
                    let body = Components.Schemas.UpdatePlayRequest(listenedSeconds: Int32(clamping: p.seconds))
                    _ = try await api.run { try await $0.updatePlay(path: .init(id: p.id), body: .json(body)).noContent }
                }
                // It still plays, and more was heard meanwhile: send it again.
                if let now = plays.first(where: { $0.id == p.id }), now != p { continue }
            } catch {
                guard !Self.keeps(error) else {
                    Log.player.info("\(self.plays.count, privacy: .public) plays not sent: \(error.localizedDescription, privacy: .public)")
                    return
                }
                PlayLog.add("dropped play \(p.id): \(error.localizedDescription)")
            }
            plays.removeAll { $0.id == p.id }
            store?.send(.sent(p.id))
        }
    }
}
