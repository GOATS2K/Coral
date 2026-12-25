import Foundation

/// One play on its way to the server: its request (with the play's id and start time) and the seconds heard so far.
/// `APIPlaySink` keeps it while the track plays, and `UnsentPlays` until the server has it.
@MainActor
final class UnsentPlay {
    let request: Components.Schemas.LogPlayRequest
    var seconds: Int
    /// The server has the start.
    fileprivate(set) var started = false
    /// The server refused it for good.
    fileprivate(set) var refused = false

    init(_ request: Components.Schemas.LogPlayRequest, seconds: Int = 0) {
        self.request = request
        self.seconds = seconds
    }

    var id: String { request.id ?? "" }
}

/// One account's plays that the server doesn't have yet. Every play goes through here: it is saved in the app database,
/// sent, and then removed. A play that can't be sent waits for the next `send`. `AppModel` gives the next account a list
/// of its own.
@MainActor
final class UnsentPlays {
    /// Oldest first.
    private(set) var plays: [UnsentPlay] = []
    private var store: LibraryStore?
    /// The last `send`; the next one waits for it.
    private var sending: Task<Void, Never>?

    init(store: LibraryStore?) { self.store = store }

    /// What was saved, at launch. Plays since launch come after it.
    func apply(_ saved: [LibraryStore.SavedPlay]) {
        let have = Set(plays.map(\.id))
        plays = saved.filter { !have.contains($0.request.id ?? "") }.map { UnsentPlay($0.request, seconds: $0.seconds) } + plays
    }

    /// The account left the phone, and its rows are deleted: the list goes on in memory only.
    func detach() { store = nil }

    /// Saves the play with its seconds, until the server has it.
    func add(_ p: UnsentPlay) {
        if !plays.contains(where: { $0 === p }) { plays.append(p) }
        store?.send(.unsentPlay(.init(request: p.request, seconds: p.seconds)))
    }

    /// Sends every play, oldest first. The server knows a play by its id, so one it already has changes nothing.
    func send(_ api: CoralAPI) async {
        let before = sending
        let work = Task {
            await before?.value
            await BackgroundWork.run("send plays") { await self.sendAll(api) }
        }
        sending = work
        await work.value
    }

    private func sendAll(_ api: CoralAPI) async {
        // The server gave an error for these. They wait, and the plays after them go on.
        var failed = Set<String>()
        while !Task.isCancelled, let p = plays.first(where: { !failed.contains($0.id) }) {
            let seconds = p.seconds
            do {
                if !p.started {
                    try await start(p, api)
                    p.started = true
                }
                if seconds > 0 {
                    let body = Components.Schemas.UpdatePlayRequest(listenedSeconds: Int32(clamping: seconds))
                    _ = try await api.run { try await $0.updatePlay(path: .init(id: p.id), body: .json(body)).noContent }
                }
                Log.player.debug("play \(p.id, privacy: .public): sent, \(seconds, privacy: .public) s")
                // More was heard meanwhile.
                if p.seconds > seconds { continue }
            } catch {
                PlayLog.add("couldn't send play \(p.id) of \(p.request.trackId): \(error.localizedDescription)")
                switch error as? APIError {
                case .notFound, .refused: p.refused = true
                case .unreachable, .timedOut, .unauthorized: return
                default:
                    failed.insert(p.id)
                    continue
                }
            }
            plays.removeAll { $0 === p }
            store?.send(.removeUnsentPlay(p.id))
        }
    }

    private func start(_ p: UnsentPlay, _ api: CoralAPI) async throws {
        var body = p.request
        if let t = body.playedAt, !Self.sendsTime(t) { body.playedAt = nil }
        do {
            _ = try await api.run { [body] in try await $0.logPlay(body: .json(body)).noContent }
        } catch APIError.refused where body.playedAt != nil {
            // The phone's clock is fast: the server says that the time is in the future.
            body.playedAt = nil
            _ = try await api.run { [body] in try await $0.logPlay(body: .json(body)).noContent }
        }
    }

    /// Without a time the server takes its own: for a play that starts now, and for a start time ahead of the clock.
    nonisolated static func sendsTime(_ start: Date, now: Date = Date()) -> Bool { now.timeIntervalSince(start) >= 10 }
}
