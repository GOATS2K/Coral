import Foundation
import os

/// What a download task is for. Kept in the task's `taskDescription`, so a file that lands after a relaunch goes to
/// the right place with no app state.
struct DownloadTag: Hashable, Sendable {
    var item: String
    var track: String
    var container: String

    var text: String { [item, track, container].joined(separator: "\n") }

    init(item: String, track: String, container: String) {
        self.item = item; self.track = track; self.container = container
    }

    init?(_ text: String?) {
        let p = text?.split(separator: "\n", omittingEmptySubsequences: false).map(String.init) ?? []
        guard p.count == 3, p.allSatisfy({ !$0.isEmpty }) else { return nil }
        self.init(item: p[0], track: p[1], container: p[2])
    }

    /// The file's name in the Downloads folder.
    var fileName: String { "\(track).\(container)" }
}

/// What the download session tells `Downloads`, in order.
enum DownloadEvent: Sendable {
    /// Bytes received so far by a task, and its speed (a few times a second per task).
    case progress(id: Int, tag: DownloadTag, transfer: Transfer)
    /// The server answered. On 200 the file is in the Downloads folder with `size` bytes; on any other code nothing
    /// was kept.
    case finished(id: Int, tag: DownloadTag, status: Int, size: Int64)
    /// The task ended without an answer: cancelled, or a network error.
    case failed(id: Int, tag: DownloadTag, cancelled: Bool, message: String)
    /// iOS delivered every event it had for the session (after a launch or wake for it).
    case allDelivered
}

/// A task the session still runs (also one from before a relaunch).
struct RunningDownload: Sendable, Equatable {
    var id: Int
    var tag: DownloadTag
    var bytes: Int64
}

/// The file transfers of downloads. The app's is `DownloadSession` (a background URLSession); tests use a fake.
protocol DownloadTransport: AnyObject, Sendable {
    /// The events from now on. One reader: a second call ends the first stream.
    func subscribe() -> AsyncStream<DownloadEvent>
    /// The tasks that still run.
    func running() async -> [RunningDownload]
    /// Starts a task and returns its id. `mobile`: it may use mobile data and Low Data Mode.
    func start(_ url: URL, tag: DownloadTag, mobile: Bool) -> Int
    func cancel(_ id: Int)
    /// Cancels every task (Remove all, Sign out).
    func cancelAll()
    /// Waits, after `cancelAll`, until the tasks have ended: a file that still landed is in the folder then.
    func ended() async
}

/// The background URLSession for downloads: transfers go on while Coral is suspended, and iOS launches Coral again
/// for their events (`AppDelegate`). Created once, at launch, with the same identifier every time, so it reconnects
/// to the tasks of an earlier run.
final class DownloadSession: NSObject, DownloadTransport, URLSessionDownloadDelegate, @unchecked Sendable {
    // @unchecked Sendable: `session` and `folder` are set once in init. `events` and `throttles` are read and written
    // only on `queue`, the session's serial delegate queue (subscribe() hops onto it too).

    static let identifier = "app.coral.ios.downloads"
    /// How many files download at once (see docs/plans/388-…): the server transcodes a job's tracks in order, so 2
    /// requests are both for the next tracks, and one keeps the link busy while the other waits on a transcode.
    static let connections = 2

    /// The app's background session. Made at launch (AppModel), and by the app delegate when iOS launches Coral for
    /// its events.
    static let shared = DownloadSession(folder: Downloads.dir)

    /// The transport for the app's own Downloads (Coral's own session while it runs, this one otherwise; see
    /// `DownloadLink`): the first AppModel (CoralApp's) gets it. Later ones (previews, shot cases and unit tests in
    /// the app) get none, so they never take its events.
    @MainActor static func claim() -> DownloadTransport? {
        guard !claimed else { return nil }
        claimed = true
        return DownloadLink(inApp: DownloadSession(folder: Downloads.dir, background: false), background: shared)
    }
    @MainActor private static var claimed = false

    private static let log = Log.downloads
    private let folder: URL
    private let queue: OperationQueue = {
        let q = OperationQueue()
        q.maxConcurrentOperationCount = 1
        q.name = "app.coral.ios.downloads"
        q.qualityOfService = .utility
        return q
    }()
    private var session: URLSession!
    private var events: AsyncStream<DownloadEvent>.Continuation?
    /// Events from before anyone subscribed (a background launch delivers them before `Downloads` reads).
    private var early: [DownloadEvent] = []
    private var throttles: [Int: DownloadProgressThrottle] = [:]
    /// Tasks whose answer was sent as `finished`: their completion sends nothing more.
    private var answered: Set<Int> = []

    /// `background` false: a session in Coral itself, which stops when Coral is suspended (see `DownloadLink`).
    init(folder: URL, background: Bool = true) {
        self.folder = folder
        super.init()
        let c: URLSessionConfiguration
        if background {
            c = .background(withIdentifier: Self.identifier)
            c.sessionSendsLaunchEvents = true
            c.isDiscretionary = false
        } else {
            c = .default
        }
        c.httpMaximumConnectionsPerHost = Self.connections
        // A background session doesn't fail a request that sends nothing (checked: a 25 s hold passed a 10 s limit);
        // Downloads keeps the 90 s idle limit itself while Coral runs. Set anyway for the system's own checks.
        c.timeoutIntervalForRequest = 90
        // The signed links last 24 h.
        c.timeoutIntervalForResource = 24 * 3600
        session = URLSession(configuration: c, delegate: self, delegateQueue: queue)
    }

    var configuration: URLSessionConfiguration { session.configuration }

    func subscribe() -> AsyncStream<DownloadEvent> {
        let (stream, continuation) = AsyncStream<DownloadEvent>.makeStream()
        queue.addOperation { [self] in
            events?.finish()
            events = continuation
            for e in early { continuation.yield(e) }
            early = []
        }
        return stream
    }

    func running() async -> [RunningDownload] {
        await session.allTasks.compactMap { t in
            guard t.state == .running || t.state == .suspended, let tag = DownloadTag(t.taskDescription) else { return nil }
            return RunningDownload(id: t.taskIdentifier, tag: tag, bytes: t.countOfBytesReceived)
        }
    }

    func start(_ url: URL, tag: DownloadTag, mobile: Bool) -> Int {
        var r = URLRequest(url: url)
        r.allowsExpensiveNetworkAccess = mobile
        r.allowsConstrainedNetworkAccess = mobile
        let t = session.downloadTask(with: r)
        t.taskDescription = tag.text
        t.resume()
        return t.taskIdentifier
    }

    func cancel(_ id: Int) {
        session.getAllTasks { tasks in tasks.first { $0.taskIdentifier == id }?.cancel() }
    }

    func cancelAll() {
        session.getAllTasks { tasks in tasks.forEach { $0.cancel() } }
    }

    func ended() async {
        // A cancelled task leaves the list in a moment. At most 5 s, for one iOS doesn't let go.
        for _ in 0..<100 {
            if await session.allTasks.isEmpty { break }
            try? await Task.sleep(for: .milliseconds(50))
        }
        // Its last delegate call may still run.
        await withCheckedContinuation { k in queue.addOperation { k.resume() } }
    }

    private func send(_ e: DownloadEvent) {
        if let events { events.yield(e) } else { early.append(e) }
    }

    // MARK: URLSessionDownloadDelegate (on `queue`)

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didWriteData bytesWritten: Int64,
                    totalBytesWritten: Int64, totalBytesExpectedToWrite: Int64) {
        guard let tag = DownloadTag(downloadTask.taskDescription) else { return }
        let id = downloadTask.taskIdentifier
        let now = ProcessInfo.processInfo.systemUptime
        let throttle = throttles[id] ?? DownloadProgressThrottle(started: now)
        throttles[id] = throttle
        if let t = throttle.take(totalBytesWritten, at: now) { send(.progress(id: id, tag: tag, transfer: t)) }
    }

    func urlSession(_ session: URLSession, downloadTask: URLSessionDownloadTask, didFinishDownloadingTo location: URL) {
        guard let tag = DownloadTag(downloadTask.taskDescription) else {
            Self.log.error("a finished download has no tag")
            return
        }
        let id = downloadTask.taskIdentifier
        let status = (downloadTask.response as? HTTPURLResponse)?.statusCode ?? 0
        // iOS deletes the temporary file when this returns: place it now.
        do {
            let size = try Self.place(location, status: status, to: folder.appending(path: tag.fileName))
            answered.insert(id)
            send(.finished(id: id, tag: tag, status: status, size: size ?? 0))
        } catch {
            Self.log.error("\(tag.fileName, privacy: .public): \(error.localizedDescription, privacy: .public)")
        }
    }

    func urlSession(_ session: URLSession, task: URLSessionTask, didCompleteWithError error: Error?) {
        let id = task.taskIdentifier
        throttles[id] = nil
        guard answered.remove(id) == nil, let tag = DownloadTag(task.taskDescription) else { return }
        let cancelled = (error as? URLError)?.code == .cancelled
        send(.failed(id: id, tag: tag, cancelled: cancelled, message: error?.localizedDescription ?? "no file"))
    }

    func urlSessionDidFinishEvents(forBackgroundURLSession session: URLSession) {
        send(.allDelivered)
    }

    // MARK: Files

    /// Moves a finished download's file into place on HTTP 200 and returns its size; on any other code the file (the
    /// server's error body) is deleted and nil returned. Off the main thread.
    static func place(_ tmp: URL, status: Int, to dest: URL) throws -> Int64? {
        let fm = FileManager.default
        guard status == 200 else {
            try? fm.removeItem(at: tmp)
            return nil
        }
        try? fm.removeItem(at: dest)
        try fm.moveItem(at: tmp, to: dest)
        return (try? fm.attributesOfItem(atPath: dest.path)[.size] as? NSNumber)?.int64Value ?? 0
    }
}
