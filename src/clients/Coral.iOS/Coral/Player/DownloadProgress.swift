import Foundation
import Synchronization

/// The files downloading now: bytes written and the speed in bytes per second, averaged over each file and added
/// up. `tracks` holds each file's bytes, so an item counts only its own.
struct Transfer: Equatable, Sendable {
    var bytes: Int64
    var speed: Double
    var tracks: [String: Int64] = [:]
}

/// Lets a file's byte counts through at most once per `interval`, so progress reaches the main actor a few times a
/// second (URLSession reports every network chunk, hundreds a second). Made once per file; fed from the KVO callback.
final class DownloadProgressThrottle: Sendable {
    static let interval: TimeInterval = 0.25

    private struct State {
        var last: TimeInterval?
        var bytes: Int64 = 0
    }

    private let started: TimeInterval
    private let interval: TimeInterval
    /// KVO can call from any of URLSession's queues. The lock is held only for the few lines below (never across an
    /// `await`).
    private let state = Mutex(State())

    /// `started` is when the request went out (the server can hold it while it transcodes): the speed counts from it.
    init(started: TimeInterval, interval: TimeInterval = DownloadProgressThrottle.interval) {
        self.started = started
        self.interval = interval
    }

    /// The count to show, or nil when the last one passed less than `interval` ago or the count is the same.
    /// The speed is 0 in the first half second, when it would jump about.
    func take(_ bytes: Int64, at now: TimeInterval) -> Transfer? {
        let pass = state.withLock { s in
            guard bytes != s.bytes else { return false }
            if let last = s.last, now - last < interval { return false }
            s.last = now
            s.bytes = bytes
            return true
        }
        guard pass else { return nil }
        let seconds = now - started
        return Transfer(bytes: bytes, speed: seconds > 0.5 ? Double(bytes) / seconds : 0)
    }
}
