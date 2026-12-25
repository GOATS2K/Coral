import Foundation
import Observation

/// Follows the server's scans while a library tab is on screen: the music of a first scan appears by itself, and a tab
/// with no albums can say whether the library loads, a scan reads it, or it is empty. Part of `AppModel`.
@MainActor @Observable
final class FirstScan {
    /// The server's scans. `held`: a folder waits for the admin's answer about the GPU.
    struct Answer: Sendable {
        var scans: [Components.Schemas.ScanJobProgress] = []
        var held = false
    }

    /// The scan going on, for the line of a tab with no albums.
    private(set) var state = FolderScanState.idle
    /// No scan was going on, and a library load after that had no albums.
    private(set) var confirmedEmpty = false
    /// Why the scans could not be read.
    private(set) var error: String?

    @ObservationIgnored private let isEmpty: @MainActor () -> Bool
    @ObservationIgnored private let read: @MainActor () async throws -> Answer
    @ObservationIgnored private let load: @MainActor () async -> Bool
    @ObservationIgnored private let now: () -> Date
    /// The scans were read since the page opened.
    @ObservationIgnored private var asked = false
    /// A scan ended: the library loads once more.
    @ObservationIgnored private var ended = false
    @ObservationIgnored private var lastLoad = Date.distantPast
    /// The scans' added tracks at the last library load.
    @ObservationIgnored private var addedAtLoad = 0
    /// Bumped on sign out: a round that ends after it writes nothing.
    @ObservationIgnored private var generation = 0

    /// The most often the library loads during a scan, once it has albums.
    static let loadEvery: TimeInterval = 10

    /// `load` is true when the library loaded.
    init(isEmpty: @escaping @MainActor () -> Bool, read: @escaping @MainActor () async throws -> Answer,
         load: @escaping @MainActor () async -> Bool, now: @escaping () -> Date = Date.init) {
        self.isEmpty = isEmpty
        self.read = read
        self.load = load
        self.now = now
    }

    /// Asks in rounds until its task is cancelled.
    func watch() async {
        asked = false
        await Poll().run(busy: { state.busy || ended || (isEmpty() && !confirmedEmpty) }) { await round() }
    }

    /// Reads the scans, then loads the library when it has to.
    func round() async {
        // Albums, and no scan going on: nothing to follow until the page opens again.
        guard isEmpty() || !asked || state.busy || ended else { return }
        let session = generation
        var added = addedAtLoad, noScan = false
        do {
            let answer = try await read()
            guard session == generation, !Task.isCancelled else { return }
            let next = FolderScanState(answer.scans, held: answer.held)
            if state.busy, !next.busy { ended = true }
            if next.busy { confirmedEmpty = false }
            if state != next { state = next }
            error = nil
            asked = true
            added = answer.scans.reduce(0) { $0 + Int($1.tracksAdded) }
            noScan = !next.busy
        } catch {
            guard session == generation, !Task.isCancelled else { return }
            self.error = error.localizedDescription
        }
        let moreTracks = state.busy && added != addedAtLoad && now().timeIntervalSince(lastLoad) >= Self.loadEvery
        guard isEmpty() || ended || moreTracks else { return }
        guard await load(), session == generation else { return }
        lastLoad = now()
        addedAtLoad = added
        if noScan {
            ended = false
            confirmedEmpty = isEmpty()
        }
    }

    /// Sign out.
    func reset() {
        generation += 1
        state = .idle; confirmedEmpty = false; error = nil
        asked = false; ended = false; lastLoad = .distantPast; addedAtLoad = 0
    }

    #if DEBUG
    func design(state: FolderScanState = .idle, confirmedEmpty: Bool = false) {
        self.state = state; self.confirmedEmpty = confirmedEmpty
    }
    #endif
}
