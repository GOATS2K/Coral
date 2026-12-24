import Foundation
import os

/// The downloads' transport: Coral's own URLSession while Coral runs, the background session (`DownloadSession.shared`)
/// when iOS may suspend it.
///
/// Measured on an iPhone 15 Pro Max on Wi-Fi (2026-12-21): the background session ran at about 75 MB/s while Coral was
/// on screen, but at about 20 MB/s with stalls of 5–9 s once Coral left it, even while Coral kept running (music
/// playing), and it told Coral only of finished files, so the Live Activity moved once per file. Coral's own session
/// runs at full speed and reports bytes as they come. `handOver()` moves its transfers to the background session
/// before iOS suspends Coral; they start again from 0 there. `Downloads` sees one transport with ids that stay.
final class DownloadLink: DownloadTransport, @unchecked Sendable {
    // @unchecked Sendable: every field below is read and written only under `lock`.

    private struct Job {
        var url: URL?
        var tag: DownloadTag
        var mobile: Bool
        /// The task's id in its session.
        var inner: Int
        var inApp: Bool
    }

    private static let log = Log.downloads
    private let inApp: DownloadTransport
    private let background: DownloadTransport
    private let lock = NSLock()
    private var jobs: [Int: Job] = [:]
    /// A session's task id → the id `Downloads` knows.
    private var fromInApp: [Int: Int] = [:]
    private var fromBackground: [Int: Int] = [:]
    private var nextId = 0
    private var useInApp = true
    private var readers: [Task<Void, Never>] = []

    init(inApp: DownloadTransport, background: DownloadTransport) {
        self.inApp = inApp
        self.background = background
    }

    /// Where new transfers start: Coral's own session (true, while Coral runs) or the background one.
    var startsInApp: Bool {
        get { lock.withLock { useInApp } }
        set { lock.withLock { useInApp = newValue } }
    }

    /// Transfers that run in Coral's own session now.
    var inAppCount: Int { lock.withLock { jobs.values.filter(\.inApp).count } }

    func subscribe() -> AsyncStream<DownloadEvent> {
        let (stream, continuation) = AsyncStream<DownloadEvent>.makeStream()
        let a = inApp.subscribe(), b = background.subscribe()
        let tasks = [
            Task { [weak self] in for await e in a { if let e = self?.map(e, inApp: true) { continuation.yield(e) } } },
            Task { [weak self] in for await e in b { if let e = self?.map(e, inApp: false) { continuation.yield(e) } } },
        ]
        lock.withLock {
            readers.forEach { $0.cancel() }
            readers = tasks
        }
        return stream
    }

    func running() async -> [RunningDownload] {
        let a = await inApp.running(), b = await background.running()
        return lock.withLock {
            a.compactMap { r in fromInApp[r.id].map { RunningDownload(id: $0, tag: r.tag, bytes: r.bytes) } }
                + b.map { r in RunningDownload(id: backgroundId(r.id, r.tag), tag: r.tag, bytes: r.bytes) }
        }
    }

    func start(_ url: URL, tag: DownloadTag, mobile: Bool) -> Int {
        lock.withLock {
            nextId += 1
            let id = nextId
            if useInApp {
                let inner = inApp.start(url, tag: tag, mobile: mobile)
                fromInApp[inner] = id
                jobs[id] = Job(url: url, tag: tag, mobile: mobile, inner: inner, inApp: true)
            } else {
                let inner = background.start(url, tag: tag, mobile: mobile)
                fromBackground[inner] = id
                jobs[id] = Job(url: url, tag: tag, mobile: mobile, inner: inner, inApp: false)
            }
            return id
        }
    }

    func cancel(_ id: Int) {
        guard let job = lock.withLock({ forget(id) }) else { return }
        (job.inApp ? inApp : background).cancel(job.inner)
    }

    func cancelAll() {
        lock.withLock {
            jobs = [:]; fromInApp = [:]; fromBackground = [:]
        }
        inApp.cancelAll()
        background.cancelAll()
    }

    func ended() async {
        await inApp.ended()
        await background.ended()
    }

    /// iOS may suspend Coral now: new transfers start in the background session, and the ones in Coral's own session
    /// start again there (with the same ids), so they go on without Coral.
    func handOver() {
        let moved: Int = lock.withLock {
            useInApp = false
            var n = 0
            for (id, job) in jobs where job.inApp {
                guard let url = job.url else { continue }
                // Its cancel event finds no id, so Downloads never hears of it.
                fromInApp[job.inner] = nil
                inApp.cancel(job.inner)
                let inner = background.start(url, tag: job.tag, mobile: job.mobile)
                fromBackground[inner] = id
                jobs[id]?.inner = inner
                jobs[id]?.inApp = false
                n += 1
            }
            return n
        }
        Self.log.notice("handed \(moved) downloads to the background session")
    }

    // MARK: Ids (under `lock`)

    /// An event with the id `Downloads` knows. Nil for a task it doesn't know (one moved or cancelled here).
    private func map(_ e: DownloadEvent, inApp fromApp: Bool) -> DownloadEvent? {
        lock.withLock {
            func id(_ inner: Int, _ tag: DownloadTag) -> Int? {
                fromApp ? fromInApp[inner] : backgroundId(inner, tag)
            }
            switch e {
            case .progress(let inner, let tag, let transfer):
                return id(inner, tag).map { .progress(id: $0, tag: tag, transfer: transfer) }
            case .finished(let inner, let tag, let status, let size):
                guard let id = id(inner, tag) else { return nil }
                _ = forget(id)
                return .finished(id: id, tag: tag, status: status, size: size)
            case .failed(let inner, let tag, let cancelled, let message):
                guard let id = id(inner, tag) else { return nil }
                _ = forget(id)
                return .failed(id: id, tag: tag, cancelled: cancelled, message: message)
            case .allDelivered:
                // Only the background session's: it is iOS waiting for Coral.
                return fromApp ? nil : .allDelivered
            }
        }
    }

    /// The id of a background task. One from an earlier run (or never seen) gets an id now.
    private func backgroundId(_ inner: Int, _ tag: DownloadTag) -> Int {
        if let id = fromBackground[inner] { return id }
        nextId += 1
        fromBackground[inner] = nextId
        jobs[nextId] = Job(url: nil, tag: tag, mobile: true, inner: inner, inApp: false)
        return nextId
    }

    private func forget(_ id: Int) -> Job? {
        guard let job = jobs.removeValue(forKey: id) else { return nil }
        if job.inApp { fromInApp[job.inner] = nil } else { fromBackground[job.inner] = nil }
        return job
    }
}
