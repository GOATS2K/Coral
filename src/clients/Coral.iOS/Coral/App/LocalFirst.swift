import Foundation
import Observation

/// What a local-first page shows (R90).
enum LoadState<Value> {
    /// Nothing on the phone yet, and the server hasn't answered: the page's spinner (R17PageLoading).
    case loading
    /// What's on the phone, while the server is asked.
    case local(Value)
    /// The server's answer.
    case loaded(Value)
    /// The server didn't answer (in time). `local` is what stays on screen: what was showing, or what's on the
    /// phone. With it the page shows the R90 notice; without it R17PageError with `message`.
    case failed(local: Value?, message: String)
}

/// Offline-first loading (task 105): a page shows what's on the phone at once, asks the server with a time limit,
/// and never swaps content it already shows for a spinner. A failed or slow answer keeps the local content.
///
/// Plain Swift (no SwiftUI) so CoralTests can drive it with a fake server call.
@MainActor @Observable
final class LocalFirst<Value> {
    private(set) var state: LoadState<Value> = .loading

    init() {}

    /// What's on screen: the server's answer, or what's on the phone.
    var value: Value? {
        switch state {
        case .loading: nil
        case .local(let v), .loaded(let v): v
        case .failed(let v, _): v
        }
    }

    /// The server didn't answer and there's something to show: R90's "Couldn’t reach <server>." above it.
    var failedWithContent: Bool {
        if case .failed(let v, _) = state { return v != nil }
        return false
    }

    /// The server didn't answer and there's nothing to show: R17PageError's message.
    var errorMessage: String? {
        if case .failed(nil, let m) = state { return m }
        return nil
    }

    /// True once the server's answer is showing.
    var loaded: Bool {
        if case .loaded = state { return true }
        return false
    }

    /// Shows `local` (unless something is already showing), then asks `remote` for at most `timeout` seconds.
    /// A cancelled load (the page went away) changes nothing. Calling it again is Try again: what shows stays.
    func load(local: Value?, timeout: Double, remote: @escaping @Sendable () async throws -> Value) async where Value: Sendable {
        if value == nil, let local { state = .local(local) }
        if value == nil, case .failed = state { state = .loading }
        do {
            let v = try await withTimeout(timeout, remote)
            guard !Task.isCancelled else { return }
            state = .loaded(v)
        } catch {
            guard !Task.isCancelled else { return }
            state = .failed(local: value ?? local, message: error.localizedDescription)
        }
    }

    /// Replaces what's on the phone without asking the server (offline, or the local data changed).
    func show(local: Value?) {
        if let local { state = .local(local) } else if !loaded { state = .loading }
    }

    /// Back to nothing (the page's subject changed).
    func reset() { state = .loading }
}
