import BackgroundTasks
import os
import UIKit

/// Keeps Coral running while downloads go on, so they stay in Coral's own session (full speed, the Live Activity
/// updated each second): a continued processing task (iOS 26), asked for while Coral is on screen. iOS shows its own
/// progress for it. Without one (refused, or ended by iOS or the user), the transfers move to the background session
/// (`DownloadLink.handOver()`) when Coral leaves the screen or the task ends.
@MainActor
final class DownloadsAwake {
    /// Info.plist's BGTaskSchedulerPermittedIdentifiers holds "<this>.*"; each request adds its own suffix.
    static let prefix = "app.coral.ios.downloads"
    private static let log = Logger(subsystem: "app.coral.ios", category: "downloads")
    /// Each request's handler reaches the instance here.
    private static weak var current: DownloadsAwake?

    private let link: DownloadLink
    private var task: BGContinuedProcessingTask?
    /// A request is with iOS and hasn't started yet.
    private var asked = false
    private var shown: (title: String, subtitle: String)?

    init(link: DownloadLink) {
        self.link = link
        Self.current = self
        let c = NotificationCenter.default
        c.addObserver(forName: UIApplication.didEnterBackgroundNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.leftScreen() }
        }
        c.addObserver(forName: UIApplication.willEnterForegroundNotification, object: nil, queue: .main) { [weak self] _ in
            MainActor.assumeIsolated { self?.link.startsInApp = true }
        }
    }

    /// Each second while anything is queued (from the Live Activity's loop), and nil once the queue is empty.
    func follow(_ s: DownloadActivityAttributes.ContentState?) {
        guard let s else { return end() }
        let title = s.title, subtitle = "\(s.done) of \(s.total) tracks"
        if let task {
            task.progress.completedUnitCount = Int64(s.fraction * 1000)
            if shown?.title != title || shown?.subtitle != subtitle {
                task.updateTitle(title, subtitle: subtitle)
                shown = (title, subtitle)
            }
        } else if !asked, UIApplication.shared.applicationState == .active {
            ask(title: title, subtitle: subtitle)
        }
    }

    private func ask(title: String, subtitle: String) {
        // Registered with its own identifier, just before it is submitted: a submission with no handler for its exact
        // identifier stops the app (registering the wildcard "<prefix>.*" doesn't count; crashed on 2026-12-21).
        // Continued processing tasks may register after launch, each identifier once.
        let id = "\(Self.prefix).\(UUID().uuidString)"
        let registered = BGTaskScheduler.shared.register(forTaskWithIdentifier: id, using: .main) { t in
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
        t.expirationHandler = { [weak self] in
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
        task.progress.completedUnitCount = task.progress.totalUnitCount
        task.setTaskCompleted(success: true)
        self.task = nil
    }

    /// Coral left the screen. With no task keeping it running, iOS suspends it in a few seconds.
    private func leftScreen() {
        guard task == nil else { return }
        link.handOver()
    }
}
