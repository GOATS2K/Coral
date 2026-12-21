import ActivityKit
import UIKit

/// Keeps the download Live Activity in step with the queue: started with the first download, updated
/// about once a second while anything is queued, ended when the queue is empty.
@MainActor
final class LiveDownloads {
    typealias State = DownloadActivityAttributes.ContentState
    private var activity: Activity<DownloadActivityAttributes>?
    private var last: State?
    private var ticker: Task<Void, Never>?
    private var art: (item: String, data: Data?)?
    private unowned let downloads: Downloads

    init(_ downloads: Downloads) {
        self.downloads = downloads
        // One from an earlier run can't be updated any more (the app was killed): end it.
        for a in Activity<DownloadActivityAttributes>.activities { Task { await a.end(nil, dismissalPolicy: .immediate) } }
    }

    /// Stop: the activity goes at once (the expanded Island used to stay about 4 s).
    func endNow() async {
        ticker?.cancel(); ticker = nil
        activity = nil; last = nil; art = nil
        let all = Activity<DownloadActivityAttributes>.activities
        NSLog("[Downloads] Stop: ending %d Live Activities", all.count)
        for a in all { await a.end(nil, dismissalPolicy: .immediate) }
        NSLog("[Downloads] Stop: ended; %d left active", Activity<DownloadActivityAttributes>.activities.filter { $0.activityState == .active }.count)
    }

    /// Starts the once-a-second updates if they aren't running.
    func wake() {
        guard ticker == nil else { return }
        ticker = Task { [weak self] in
            while let self, !Task.isCancelled {
                let state = await self.state()
                await self.show(state)
                if state == nil { break }
                try? await Task.sleep(for: .seconds(1))
            }
            if !Task.isCancelled { self?.ticker = nil }
        }
    }

    #if DEBUG
    /// UI tests (-uitest-live-demo / -uitest-live-waiting / -uitest-live-stale): the activity in a fixed state, for
    /// screenshots. Stale: sent 3 minutes ago, stale 4 s after it starts (iOS refuses a start that is stale already).
    func demo(waiting: Bool, stale: Bool = false) {
        ticker?.cancel()
        let s = State(title: "A Little While Longer", artist: "Lenzman", more: waiting ? 0 : 2, done: 5, total: 8, fraction: 0.62,
                      speed: waiting ? 0 : 4.2e6, secondsLeft: waiting ? nil : 40, waiting: waiting ? "Waiting for Wi-Fi" : nil, art: nil,
                      updated: .now.addingTimeInterval(stale ? -180 : 0))
        Task { await show(s, staleDate: stale ? .now.addingTimeInterval(4) : nil) }
    }
    #endif

    private func state() async -> State? {
        let d = downloads
        let queue = d.queue
        guard let cur = queue.first else { return nil }
        let p = d.progress(cur)
        var waiting: String?
        if let app = d.app, app.onMobile, !app.downloadOnMobile { waiting = "Waiting for Wi-Fi" }
        else if d.failed.contains(cur.id) { waiting = "Waiting for the server" }
        let active = waiting == nil && d.isActive(cur)
        let speed = active ? ((d.transfer?.speed ?? 0) / 1e5).rounded() * 1e5 : 0   // 0.1 MB/s steps: fewer updates
        let left = active && speed > 0 && p.bytesTotal > p.bytesDone ? Double(p.bytesTotal - p.bytesDone) / speed : nil
        return State(title: cur.title, artist: cur.artistLine.isEmpty ? cur.kind : cur.artistLine, more: queue.count - 1,
                     done: p.done, total: p.total, fraction: (p.fraction * 100).rounded(.down) / 100, speed: speed,
                     secondsLeft: left.map { $0 < 60 ? $0.rounded() : ($0 / 60).rounded() * 60 }, waiting: waiting,
                     art: await cover(cur))
    }

    private func show(_ state: State?, staleDate: Date? = nil) async {
        guard let state else {
            if let a = activity { await a.end(nil, dismissalPolicy: .immediate) }
            activity = nil; last = nil; art = nil
            return
        }
        guard state != last else { return }
        last = state
        let content = ActivityContent(state: state, staleDate: staleDate)
        if let a = activity, a.activityState == .active {
            await a.update(content)
        } else if ActivityAuthorizationInfo().areActivitiesEnabled {
            do { activity = try Activity.request(attributes: DownloadActivityAttributes(), content: content) }
            catch { NSLog("[Downloads] Live Activity: %@", error.localizedDescription) }
        }
    }

    /// The item's cover as a 96px JPEG small enough for the activity's 4 KB, fetched once per item.
    private func cover(_ i: Downloads.Item) async -> Data? {
        if let art, art.item == i.id { return art.data }
        var data: Data?
        if let url = downloads.app?.api?.url(i.artwork?.small ?? i.artwork?.medium),
           let (raw, _) = try? await NetworkLimits.shared.data(from: url), let image = UIImage(data: raw) {
            let size = CGSize(width: 96, height: 96)
            let format = UIGraphicsImageRendererFormat(); format.scale = 1
            let small = UIGraphicsImageRenderer(size: size, format: format).image { _ in image.draw(in: CGRect(origin: .zero, size: size)) }
            for q in [0.6, 0.4, 0.25] { if let j = small.jpegData(compressionQuality: q), j.count < 2800 { data = j; break } }
        }
        art = (i.id, data)
        return data
    }
}
