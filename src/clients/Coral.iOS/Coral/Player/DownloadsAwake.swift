import BackgroundTasks
import os
import UIKit

/// Keeps Coral running while downloads go on, so they stay in Coral's own session (full speed, the Live Activity
/// updated each second). Music playing here, or Play on's silence, already keeps Coral running; otherwise a continued
/// processing task (iOS 26) does, asked for while Coral is on screen. iOS shows its own progress card for that task
/// next to the Live Activity, so it is asked for only when nothing else keeps Coral running. With neither (the
/// task refused or ended, or the music stopped off screen), the transfers move to the background session
/// (`DownloadLink.handOver()`), as iOS suspends Coral a few seconds later.
@MainActor
final class DownloadsAwake {
    /// Info.plist's BGTaskSchedulerPermittedIdentifiers holds "<this>.*"; each request adds its own suffix.
    static let prefix = "app.coral.ios.downloads"
    private static let log = Log.downloads
    /// Each request's handler reaches the instance here.
    private static weak var current: DownloadsAwake?

    private let link: DownloadLink
    private unowned let downloads: Downloads
    /// The item the task shows: at the end it gets its final count.
    private var item: String?
    private var task: BGContinuedProcessingTask?
    /// A request is with iOS and hasn't started yet.
    private var asked = false
    private var shown: (title: String, subtitle: String)?

    init(link: DownloadLink, downloads: Downloads) {
        self.link = link
        self.downloads = downloads
        Self.current = self
        let c = NotificationCenter.default
        c.addObserver(forName: UIApplication.didEnterBackgroundNotification, object: nil, queue: .main) { [weak self] _ in
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { self?.leftScreen() }
        }
        c.addObserver(forName: UIApplication.willEnterForegroundNotification, object: nil, queue: .main) { [weak self] _ in
            // queue: .main, so this runs on the main thread.
            MainActor.assumeIsolated { self?.link.startsInApp = true }
        }
    }

    /// Each second while anything is queued (from the Live Activity's loop), and nil once the queue is empty.
    func follow(_ s: DownloadActivityAttributes.ContentState?) {
        guard let s else { return end() }
        item = downloads.queue.first?.id
        let onScreen = UIApplication.shared.applicationState == .active
        let title = s.title, subtitle = "\(s.done) of \(s.total) tracks"
        if let task {
            task.progress.completedUnitCount = Int64(s.fraction * 1000)
            if shown?.title != title || shown?.subtitle != subtitle {
                task.updateTitle(title, subtitle: subtitle)
                shown = (title, subtitle)
            }
        } else if keptRunning {
            // Music or Play on: no task, so no second card.
        } else if onScreen {
            if !asked { ask(title: title, subtitle: subtitle) }
        } else if link.inAppCount > 0 {
            // Off screen, and the music or Play on just stopped: iOS suspends Coral in a few seconds.
            link.handOver()
        }
    }

    private func ask(title: String, subtitle: String) {
        // Registered with its own identifier, just before it is submitted: a submission with no handler for its exact
        // identifier stops the app (registering the wildcard "<prefix>.*" doesn't count; crashed on 2026-12-21).
        // Continued processing tasks may register after launch, each identifier once.
        let id = "\(Self.prefix).\(UUID().uuidString)"
        let registered = BGTaskScheduler.shared.register(forTaskWithIdentifier: id, using: .main) { t in
            // using: .main, so iOS calls the launch handler on the main thread.
            MainActor.assumeIsolated {
                guard let t = t as? BGContinuedProcessingTask, let me = DownloadsAwake.current else {
                    t.setTaskCompleted(success: false)
                    return
                }
                me.started(t)
            }
        }
        guard registered else {
            Self.log.error("continued processing: \(id, privacy: .public) not permitted")
            asked = true   // not again in this run
            return
        }
        let r = BGContinuedProcessingTaskRequest(identifier: id, title: title, subtitle: subtitle)
        // Now or not at all: a queued one could start after Coral left the screen.
        r.strategy = .fail
        do {
            try BGTaskScheduler.shared.submit(r)
            asked = true
        } catch {
            Self.log.error("continued processing refused: \(error.localizedDescription, privacy: .public)")
        }
    }

    private func started(_ t: BGContinuedProcessingTask) {
        asked = false
        task = t
        shown = (t.title, t.subtitle)
        t.progress.totalUnitCount = 1000
        // @Sendable: iOS may call the handler off the main thread.
        t.expirationHandler = { @Sendable [weak self] in
            Task { @MainActor in self?.expired() }
        }
        Self.log.notice("continued processing started")
    }

    /// iOS ended the task (the user stopped it, or the system needed the resources): the transfers go on without
    /// Coral.
    private func expired() {
        Self.log.notice("continued processing ended by iOS")
        task?.setTaskCompleted(success: false)
        task = nil
        if UIApplication.shared.applicationState != .active { link.handOver() }
    }

    private func end() {
        asked = false
        guard let task else { return }
        // Updated once a second, the subtitle can be a file or two behind when the last files land at once (iOS
        // showed "63 of 65 tracks" done): it gets the item's final count.
        if let item, let i = downloads.items.first(where: { $0.id == item }) {
            let p = downloads.progress(i)
            task.updateTitle(i.title, subtitle: "\(p.done) of \(p.total) tracks")
        }
        self.item = nil
        task.progress.completedUnitCount = task.progress.totalUnitCount
        task.setTaskCompleted(success: true)
        self.task = nil
    }

    /// Music playing here, or Play on's silence: iOS keeps Coral running for them.
    private var keptRunning: Bool {
        guard let p = downloads.app?.player else { return false }
        return Self.keptRunning(playing: !p.paused, stuck: p.waiting && p.error != nil, silence: p.silence.holding)
    }

    /// `stuck`: the track's link or file failed before any sound came, so no audio keeps Coral running. A track that
    /// only loads isn't stuck: a track change off screen never moves the transfers.
    static func keptRunning(playing: Bool, stuck: Bool, silence: Bool) -> Bool {
        silence || (playing && !stuck)
    }

    /// Coral left the screen. With no task keeping it running, iOS suspends it in a few seconds.
    private func leftScreen() {
        guard task == nil, !keptRunning else { return }
        link.handOver()
    }
}
