import Foundation
import UIKit

/// How long a play was really heard, from mpv's `time-pos` samples. mpv reports many times a second while audio plays
/// and the position stands still while paused or buffering, so only forward steps of at most `maxStep` are added.
/// A seek, a load or a loop calls `jumped()`, so its jump adds nothing; a backward step never adds.
struct ListenedClock {
    /// The largest step between two samples that counts as playing. A guard against a jump no reset caught.
    static let maxStep = 5.0

    private(set) var total = 0.0
    /// The last sample; nil at the start and after a jump.
    private(set) var last: Double?
    /// The last sample was a playing step: audio was flowing up to `last`.
    private(set) var flowing = false

    /// Whole seconds heard (rounded down).
    var seconds: Int { Int((total + 1e-9).rounded(.down)) }

    mutating func heard(_ t: Double) {
        if let last {
            let step = t - last
            flowing = step > 0 && step <= Self.maxStep
            if flowing { total += step }
        } else {
            flowing = false
        }
        last = t
    }

    /// The user seeked (or audio isn't flowing yet): the next sample is a new starting point.
    mutating func jumped() {
        last = nil
        flowing = false
    }
}

/// Where a play is sent: POST api/history/plays with its id, then PUT api/history/plays/{id} with the seconds heard.
@MainActor
protocol PlaySink {
    /// Logs the play. False when the server refused it: its reports are then skipped.
    func log(id: UUID, item: QueueItem) async -> Bool
    func update(id: UUID, seconds: Int) async
}

/// The app's sink for one play: the server it started on. Each request may finish with the app in the background (a
/// pause on the lock screen), so it runs as a background task. A play that can't be sent goes to the account's unsent
/// plays.
final class APIPlaySink: PlaySink {
    private let api: CoralAPI
    private let unsent: UnsentPlays
    private let started = Date()
    /// The play as `log` sent it.
    private var request: Components.Schemas.LogPlayRequest?

    init(api: CoralAPI, unsent: UnsentPlays) {
        self.api = api
        self.unsent = unsent
    }

    /// The play's request: the playlist it was played from and at most one recommendation seed (the server answers
    /// 400 to two). A seed track equal to the track is no seed (a radio's first track).
    static func request(id: UUID, item: QueueItem) -> Components.Schemas.LogPlayRequest {
        var body = Components.Schemas.LogPlayRequest(id: id.hub, trackId: item.track.id, playlistId: item.playlist)
        if let s = item.seedTrackId, s != item.track.id {
            body.seedTrackId = s
        } else {
            body.seedPlaylistId = item.seedPlaylistId
        }
        return body
    }

    func log(id: UUID, item: QueueItem) async -> Bool {
        let body = Self.request(id: id, item: item)
        request = body
        let seed = body.seedTrackId.map { ", seed track \($0)" } ?? body.seedPlaylistId.map { ", seed playlist \($0)" } ?? ""
        return await Self.inBackground("log play") { [self] in
            do {
                _ = try await api.run { try await $0.logPlay(body: .json(body)).noContent }
                Log.player.debug("play \(id.hub, privacy: .public): started \(item.track.title, privacy: .public)\(seed, privacy: .public)")
                return true
            } catch {
                PlayLog.add("couldn't log play \(id.hub) of \(item.track.id): \(error.localizedDescription)")
                return keep(0, after: error)
            }
        }
    }

    func update(id: UUID, seconds: Int) async {
        // Not sent yet: it goes with its seconds.
        if unsent.contains(id.hub) { return unsent.heard(id.hub, seconds) }
        let body = Components.Schemas.UpdatePlayRequest(listenedSeconds: Int32(clamping: seconds))
        await Self.inBackground("report play") { [self] in
            do {
                _ = try await api.run { try await $0.updatePlay(path: .init(id: id.hub), body: .json(body)).noContent }
                Log.player.debug("play \(id.hub, privacy: .public): \(seconds, privacy: .public) s")
            } catch {
                PlayLog.add("couldn't report play \(id.hub) (\(seconds) s): \(error.localizedDescription)")
                keep(seconds, after: error)
            }
        }
    }

    /// Keeps the play for later, with its start time. False: the server refused it.
    @discardableResult
    private func keep(_ seconds: Int, after error: any Error) -> Bool {
        guard var request, UnsentPlays.keeps(error) else { return false }
        request.playedAt = started
        unsent.add(UnsentPlay(request: request, seconds: seconds))
        return true
    }

    private static func inBackground<T: Sendable>(_ name: String, _ work: @escaping @MainActor () async -> T) async -> T {
        await BackgroundWork.run(name, work)
    }
}

/// Work that may finish with the app in the background. It runs as a background task; when iOS's time for it runs
/// out (about 30 s with the screen locked, less than a slow request may take), the work is cancelled and the task
/// ends, so iOS never kills the app for it.
@MainActor
enum BackgroundWork {
    /// Starts a background task: its name and the handler iOS calls when the time runs out.
    typealias Begin = @MainActor (String, @escaping @MainActor () -> Void) -> UIBackgroundTaskIdentifier
    typealias End = @MainActor (UIBackgroundTaskIdentifier) -> Void

    static func run<T: Sendable>(_ name: String, begin: Begin = Self.begin, end: @escaping End = Self.end,
                                 _ work: @escaping @MainActor () async -> T) async -> T {
        let job = Task { await work() }
        let task = Ended(end)
        task.id = begin(name) {
            job.cancel()
            task.finish()
        }
        let result = await job.value
        task.finish()
        return result
    }

    private static func begin(_ name: String, _ expired: @escaping @MainActor () -> Void) -> UIBackgroundTaskIdentifier {
        // iOS calls the handler on the main thread.
        UIApplication.shared.beginBackgroundTask(withName: name) { MainActor.assumeIsolated { expired() } }
    }

    private static func end(_ id: UIBackgroundTaskIdentifier) { UIApplication.shared.endBackgroundTask(id) }

    /// Ends the task once, whichever comes first: the work finishing or the time running out.
    @MainActor private final class Ended {
        var id = UIBackgroundTaskIdentifier.invalid
        private let end: End
        init(_ end: @escaping End) { self.end = end }
        func finish() {
            guard id != .invalid else { return }
            end(id)
            id = .invalid
        }
    }
}

/// One play on this iPhone: its own id, logged when it starts, and the seconds heard reported at the threshold, on
/// pause and when it ends. The server decides if it counts. Owned by the Player on the main actor. Requests of one
/// play run in order, and none waits on playback.
@MainActor
final class PlayReport {
    /// A play counts after this many seconds, however long the track (the server's PlayCounting.MaxSeconds).
    static let maxSeconds = 240

    /// The seconds a play of a track this long needs to count: half of it (rounded up), at most 4 minutes. The same
    /// formula as the server's PlayCounting.Threshold, so the report at the threshold is on time.
    static func threshold(_ durationSeconds: Int) -> Int { min((max(0, durationSeconds) + 1) / 2, maxSeconds) }

    let id = UUID()
    let threshold: Int
    private(set) var clock = ListenedClock()
    private(set) var sent = 0
    private var counted = false
    private let sink: PlaySink
    /// The POST: true once the server has the play. Every PUT waits for it.
    private let logged: Task<Bool, Never>
    /// The last request of this play; the next one waits for it.
    private(set) var last: Task<Void, Never>

    init(_ item: QueueItem, sink: PlaySink) {
        self.sink = sink
        threshold = Self.threshold(Int(item.track.durationInSeconds))
        let id = id
        let logged = Task { await sink.log(id: id, item: item) }
        self.logged = logged
        last = Task { _ = await logged.value }
    }

    /// A position from mpv while this iPhone plays. Reports once when the play reaches the threshold.
    func heard(_ t: Double) {
        clock.heard(t)
        guard !counted, clock.seconds >= threshold else { return }
        counted = true
        report()
    }

    func jumped() { clock.jumped() }

    /// Repeat one: mpv loops the file itself, so the only sign is the position dropping back to the start right after
    /// it was flowing near the end. A seek clears `flowing`, so it never looks like a loop.
    func loopedBack(_ t: Double, duration: Double) -> Bool {
        guard clock.flowing, let last = clock.last, duration > 0 else { return false }
        return last >= duration - 2 && t < 2
    }

    /// Sends the seconds heard so far, when they are more than the last value sent.
    func report() {
        let seconds = clock.seconds
        guard seconds > sent else { return }
        sent = seconds
        let (before, logged, sink, id) = (last, logged, sink, id)
        last = Task {
            await before.value
            // The server doesn't know a play whose POST failed.
            guard await logged.value else { return }
            await sink.update(id: id, seconds: seconds)
        }
    }
}
