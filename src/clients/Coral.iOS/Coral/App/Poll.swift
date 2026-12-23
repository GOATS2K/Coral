import Foundation

/// Loads an endpoint again and again while a page is open: every 2 s while something runs, every 10 s otherwise.
/// `wake()` ends the wait at once, so a page that has just started something (Add folder, Scan all folders now)
/// loads now and then counts 2 s, instead of finishing a 10 s wait first.
@MainActor
final class Poll {
    static let busyEvery: Duration = .seconds(2)
    static let idleEvery: Duration = .seconds(10)

    private let sleep: @Sendable (Duration) async -> Void
    private var waiting: CheckedContinuation<Void, Never>?
    /// wake() came while loading: load again without waiting.
    private var woken = false
    /// The wait in progress. A timer ends only its own wait: a cancelled sleep returns at once, and its timer must
    /// not end the next wait.
    private var currentWait = 0

    init(sleep: @escaping @Sendable (Duration) async -> Void = { try? await Task.sleep(for: $0) }) {
        self.sleep = sleep
    }

    /// Loads now, ends a wait, and loads again after a load that is running.
    func wake() {
        woken = true
        resume()
    }

    /// Runs until its task is cancelled.
    func run(busy: @MainActor () -> Bool, load: @MainActor () async -> Void) async {
        while !Task.isCancelled {
            woken = false
            await load()
            if woken || Task.isCancelled { continue }
            await wait(busy() ? Self.busyEvery : Self.idleEvery)
        }
    }

    private func wait(_ duration: Duration) async {
        let sleep = sleep
        currentWait += 1
        let id = currentWait
        let timer = Task { [weak self] in
            await sleep(duration)
            self?.timerEnded(id)
        }
        await withTaskCancellationHandler {
            await withCheckedContinuation { waiting = $0 }
        } onCancel: {
            Task { @MainActor [weak self] in self?.resume() }
        }
        timer.cancel()
    }

    private func timerEnded(_ id: Int) {
        if id == currentWait { resume() }
    }

    private func resume() {
        waiting?.resume()
        waiting = nil
    }
}
