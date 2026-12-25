// @preconcurrency: ActivityKit's `Activity` is not marked Sendable, so passing one to its own `update` or `end` (which
// are nonisolated async) counts as sending it. Coral holds and calls its activities only from this main-actor model.
@preconcurrency import ActivityKit
import UIKit

/// Keeps the download Live Activity in step with the queue: started with the first download, updated
/// about once a second while anything is queued and Coral runs, ended when the queue is empty.
///
/// While Coral is suspended the session goes on, but nothing here runs. Each update says when it goes stale
/// (`staleAfter`); then the card reads "Updated 14:32". It is updated again when the session wakes Coral
/// (`refresh()`), and every minute while Coral runs, so it never goes stale then.
@MainActor
final class LiveDownloads {
    typealias State = DownloadActivityAttributes.ContentState
    /// How long an update stays live.
    static let staleAfter: TimeInterval = 120
    /// While Coral runs, the same state is sent again after this long, so it never goes stale.
    static let resendAfter: TimeInterval = 60
    private var activity: Activity<DownloadActivityAttributes>?
    /// The last state sent (with `updated`).
    private(set) var last: State?
    private var ticker: Task<Void, Never>?
    private var art: (item: String, data: Data?)?
    /// Bumped by `endNow`: a state made before it is never shown.
    private var ends = 0
    /// Loads a cover (tests give their own).
    var loadCover: (URL) async -> Data? = { try? await NetworkLimits.shared.data(from: $0).0 }
    private unowned let downloads: Downloads

    init(_ downloads: Downloads) {
        self.downloads = downloads
        // One from an earlier run (iOS launched Coral again for the session): kept and updated while downloads go
        // on, ended when the queue is empty. Any more are ended.
        let earlier = Activity<DownloadActivityAttributes>.activities
        // Past its stale date it is `.stale`, and still on the Lock Screen: kept too (a relaunch for the session
        // usually comes after the 2 minutes).
        activity = earlier.first { Self.updatable($0.activityState) }
        for a in earlier where a.id != activity?.id { Task { await a.end(nil, dismissalPolicy: .immediate) } }
    }

    /// Stop: the activity goes at once (the expanded Island used to stay about 4 s).
    func endNow() async {
        ends += 1
        ticker?.cancel(); ticker = nil
        activity = nil; last = nil; art = nil
        let all = Activity<DownloadActivityAttributes>.activities
        Log.downloads.info("Stop ends \(all.count) Live Activities.")
        for a in all { await a.end(nil, dismissalPolicy: .immediate) }
        let left = Activity<DownloadActivityAttributes>.activities.filter { $0.activityState == .active }.count
        Log.downloads.info("Stop ended. \(left) still active.")
    }

    /// Starts the once-a-second updates if they aren't running.
    func wake() {
        #if DEBUG
        // A demo stays as set (the first load's wake would end it: the queue is empty).
        if demoing { return }
        #endif
        guard ticker == nil else { return }
        ticker = Task { [weak self] in
            while let self, !Task.isCancelled {
                let state = await self.state()
                // Ended while the cover loaded: showing it would start the activity again.
                guard !Task.isCancelled else { break }
                self.downloads.awake?.follow(state)
                await self.show(state, resend: true)
                if state == nil { break }
                try? await Task.sleep(for: .seconds(1))
            }
            if !Task.isCancelled { self?.ticker = nil }
        }
    }

    #if DEBUG
    /// UI tests (-uitest-live-demo / -uitest-live-waiting / -uitest-live-stale): the activity in a fixed state, for
    /// screenshots. Stale: sent 3 minutes ago, stale 4 s after it starts (iOS refuses a start that is stale already).
    private var demoing = false

    func demo(waiting: Bool, stale: Bool = false) {
        demoing = true
        ticker?.cancel(); ticker = nil
        let s = State(title: "A Little While Longer", artist: "Lenzman", more: waiting ? 0 : 2, done: 5, total: 8, fraction: 0.62,
                      speed: waiting ? 0 : 4.2e6, secondsLeft: waiting ? nil : 40, waiting: waiting ? "Waiting for Wi-Fi" : nil, art: nil,
                      updated: .now.addingTimeInterval(stale ? -180 : 0))
        Task { await show(s, staleDate: stale ? .now.addingTimeInterval(4) : nil) }
    }
    #endif

    /// One update now (the session woke Coral: a file finished or failed, or every event was delivered).
    func refresh() async {
        #if DEBUG
        if demoing { return }
        #endif
        // Also when the loop exists: woken from a suspension, it is still in its sleep, and iOS may suspend Coral
        // again before it sends. The stale date moves on even when the numbers are the same.
        let before = ends
        let state = await state()
        guard before == ends else { return }
        await show(state, force: true)
    }

    /// An activity that can still be updated: live, or stale (its numbers are old, it still shows).
    static func updatable(_ s: ActivityState) -> Bool { s == .active || s == .stale }

    /// Whether to send `state`: the numbers changed, `force` (a wake), or (with `resend`) the last one is a minute old.
    static func needsSend(_ state: State, last: State?, now: Date, resend: Bool, force: Bool) -> Bool {
        guard let last, same(last, state), !force else { return true }
        return resend && now.timeIntervalSince(last.updated ?? .distantPast) >= resendAfter
    }

    private func state() async -> State? {
        let d = downloads
        let queue = d.queue
        guard let cur = queue.first else { return nil }
        let p = d.progress(cur)
        var waiting: String?
        if let app = d.app, app.reachability.onMobile, !app.settings.downloadOnMobile { waiting = "Waiting for Wi-Fi" }
        else if d.failed.contains(cur.id) { waiting = "Waiting for the server" }
        let active = waiting == nil && d.isActive(cur)
        let speed = active ? ((d.transfer?.speed ?? 0) / 1e5).rounded() * 1e5 : 0   // 0.1 MB/s steps: fewer updates
        let left = active && speed > 0 && p.bytesTotal > p.bytesDone ? Double(p.bytesTotal - p.bytesDone) / speed : nil
        return State(title: cur.title, artist: cur.artistLine.isEmpty ? cur.kind : cur.artistLine, more: queue.count - 1,
                     done: p.done, total: p.total, fraction: (p.fraction * 100).rounded(.down) / 100, speed: speed,
                     secondsLeft: left.map { $0 < 60 ? $0.rounded() : ($0 / 60).rounded() * 60 }, waiting: waiting,
                     art: await cover(cur), updated: nil)
    }

    /// Sends the state when `needsSend`. `staleDate` is for the demo; otherwise each update goes stale `staleAfter`
    /// after it is sent.
    private func show(_ state: State?, staleDate: Date? = nil, resend: Bool = false, force: Bool = false) async {
        guard var state else {
            if let a = activity { await a.end(nil, dismissalPolicy: .immediate) }
            activity = nil; last = nil; art = nil
            return
        }
        let now = Date.now
        if staleDate == nil {
            guard Self.needsSend(state, last: last, now: now, resend: resend, force: force) else { return }
            state.updated = now
        }
        last = state
        let content = ActivityContent(state: state, staleDate: staleDate ?? now.addingTimeInterval(Self.staleAfter))
        if let a = activity, Self.updatable(a.activityState) {
            await a.update(content)
        } else if ActivityAuthorizationInfo().areActivitiesEnabled {
            do { activity = try Activity.request(attributes: DownloadActivityAttributes(), content: content) }
            catch { Log.downloads.error("Live Activity update failed. \(error.localizedDescription, privacy: .public)") }
        }
    }

    /// The same numbers, whenever they were sent.
    static func same(_ a: State, _ b: State) -> Bool {
        var a = a, b = b
        a.updated = nil; b.updated = nil
        return a == b
    }

    /// The item's cover as a 96px JPEG small enough for the activity's 4 KB, fetched once per item. Encoded as JSON,
    /// the JPEG grows by a third (base64): 2 KB leaves room for long titles and artist lines.
    private func cover(_ i: Downloads.Item) async -> Data? {
        if let art, art.item == i.id { return art.data }
        let before = ends
        var data: Data?
        if let url = downloads.app?.api?.url(i.artwork?.small ?? i.artwork?.medium),
           let raw = await loadCover(url), let image = UIImage(data: raw) {
            let size = CGSize(width: 96, height: 96)
            let format = UIGraphicsImageRendererFormat(); format.scale = 1
            let small = UIGraphicsImageRenderer(size: size, format: format).image { _ in image.draw(in: CGRect(origin: .zero, size: size)) }
            for q in [0.6, 0.4, 0.25, 0.15] { if let j = small.jpegData(compressionQuality: q), j.count < 2000 { data = j; break } }
        }
        if before == ends { art = (i.id, data) }
        return data
    }
}
