import Foundation
import os

// The runner of Downloads: it hands the missing files to the background session (DownloadSession), picks up its
// tasks after a relaunch, follows their events, keeps the 90 s idle limit and plans an item again when its links
// expire. Its state lives in Downloads (an extension can't hold stored properties).

extension Downloads {
    /// A task in the session.
    struct Flight {
        var id: Int
        var item: String
        var container: String
        var bytes: Int64 = 0
        var speed: Double = 0
        /// The order it was handed to the session in (the session starts them in about this order).
        var seq: Int = 0
    }

    /// How many tasks the session holds at once. iOS starts a task made while Coral is in the background only when
    /// it chooses, so the queue is handed over ahead, while Coral runs.
    static let maxQueued = 200
    /// A transfer with no byte for this long fails, as with today's default session (the server holds a request
    /// while it transcodes). A background session doesn't apply it, so Downloads does while Coral runs.
    static let idleLimit: TimeInterval = 90
    /// A new link refused within this time has not expired (links last 24 h): the server refuses the track.
    static let newLinkAge: TimeInterval = 3600

    /// Ends the item's file transfers (else they would finish and leave files nothing lists).
    func cancelTransfer(of i: Item) {
        let tracks = Set(i.entries.map(\.track.id))
        cancelFlights { f in f.value.item == i.id || tracks.contains(f.key) }
    }

    /// Cancels the session's tasks that match, and forgets them (their cancel events are ignored).
    func cancelFlights(where match: ((key: String, value: Flight)) -> Bool) {
        let gone = flights.filter(match)
        guard !gone.isEmpty else { return }
        for (track, f) in gone {
            transport?.cancel(f.id)
            flights[track] = nil
        }
        flightsChanged()
    }

    // MARK: Runner

    /// Hands every missing file to the session, oldest download first (up to `maxQueued` tasks). The session runs
    /// `DownloadSession.connections` at once, also while Coral is suspended.
    func run() {
        live.wake()
        guard runner == nil else { return }
        runner = Task { [weak self] in
            // What's on the phone and in the session comes with the load: before it, every file would look missing.
            await self?.ready()
            self?.enqueue()
            self?.runner = nil
        }
    }

    /// The entry still needs its file.
    func wanted(_ e: Entry) -> Bool {
        !isOnDisk(e) && e.link != nil && e.status != "Failed" && e.status != "Unavailable" && e.error == nil
    }

    func enqueue() {
        guard let transport else { return }
        let mobile = mobileAllowed
        var room = Self.maxQueued - flights.count
        var started = 0
        for i in items.reversed() where room > 0 && i.jobId != nil && !failed.contains(i.id) && !needsLinks.contains(i.id) {
            for e in i.entries where room > 0 && flights[e.track.id] == nil && wanted(e) {
                guard let link = e.link, let url = app?.api?.rebase(link) ?? URL(string: link) else { continue }
                let tag = DownloadTag(item: i.id, track: e.track.id, container: Self.container(e))
                let id = transport.start(url, tag: tag, mobile: mobile)
                nextSeq += 1
                flights[e.track.id] = Flight(id: id, item: i.id, container: tag.container, seq: nextSeq)
                #if DEBUG
                fetchesStarted.append(e.track.id)
                #endif
                room -= 1
                started += 1
            }
        }
        if started > 0 {
            lastByte = now()
            Self.log.notice("started \(started) downloads, \(self.flights.count) in the session")
        }
        flightsChanged()
    }

    /// Tasks the session still runs at launch: kept when their file is still wanted, else cancelled.
    func adopt(_ running: [RunningDownload]) {
        guard !running.isEmpty else { return }
        // The ones with bytes ran first.
        for r in running.sorted(by: { $0.bytes > $1.bytes }) {
            let wantedHere = items.first { $0.id == r.tag.item }?.entries.contains {
                $0.track.id == r.tag.track && Self.container($0) == r.tag.container && wanted($0)
            } ?? false
            if wantedHere, flights[r.tag.track] == nil {
                nextSeq += 1
                flights[r.tag.track] = Flight(id: r.id, item: r.tag.item, container: r.tag.container, bytes: r.bytes, seq: nextSeq)
            } else {
                transport?.cancel(r.id)
            }
        }
        Self.log.notice("picked up \(self.flights.count) downloads from the session")
        lastByte = now()
        flightsChanged()
    }

    /// The tracks downloading now, the meter and the idle watch follow `flights`.
    func flightsChanged() {
        updateDownloading()
        if flights.isEmpty {
            transfer = nil
            meter.stop()
            watchdog?.cancel(); watchdog = nil
        } else {
            setTransfer(force: true)
            meter.start()
            watch()
        }
    }

    /// The oldest tasks, as many as the session runs at once, and every task that got bytes. None while the
    /// transfers wait for Wi-Fi: iOS holds them, and the rows say "Waiting for Wi-Fi" as before.
    func updateDownloading() {
        if waitingForWiFi {
            if !downloadingTracks.isEmpty { downloadingTracks = [] }
            return
        }
        let oldest = flights.sorted { $0.value.seq < $1.value.seq }.prefix(DownloadSession.connections).map(\.key)
        let tracks = Set(oldest).union(flights.filter { $0.value.bytes > 0 }.keys)
        if tracks != downloadingTracks { downloadingTracks = tracks }
    }

    /// `transfer` from the flights: at most 4 times a second, unless `force` (a file started or ended).
    func setTransfer(force: Bool = false) {
        let t = now()
        guard force || t - lastTransfer >= DownloadProgressThrottle.interval else { return }
        lastTransfer = t
        var x = Transfer(bytes: 0, speed: 0)
        for (track, f) in flights where f.bytes > 0 || f.speed > 0 {
            x.bytes += f.bytes
            x.speed += f.speed
            x.tracks[track] = f.bytes
        }
        if x.speed > 0 { lastSpeed = x.speed } else { x.speed = lastSpeed }
        if x != transfer { transfer = x }
        meter.progressWritten()
    }

    /// While Coral runs: no byte for `idleLimit` fails the transfers, as the default session did. Their items wait
    /// ("Waiting for the server") until `resume()`.
    func watch() {
        guard watchdog == nil else { return }
        watchdog = Task { [weak self] in
            while !Task.isCancelled {
                let before = ProcessInfo.processInfo.systemUptime
                try? await Task.sleep(for: .seconds(5))
                guard !Task.isCancelled, let self else { return }
                self.checkIdle(slept: ProcessInfo.processInfo.systemUptime - before)
            }
        }
    }

    /// The transfers wait for Wi-Fi: on mobile data with "Download on mobile data" off, iOS holds them.
    var waitingForWiFi: Bool {
        #if DEBUG
        if let onMobileOverride { return onMobileOverride && !mobileAllowed }
        #endif
        return (app?.reachability.onMobile ?? false) && !mobileAllowed
    }

    /// `slept`: how long since the last check. Internal for tests (with a moved clock).
    func checkIdle(slept: TimeInterval = 5) {
        guard !flights.isEmpty else { return }
        // Coral was suspended (the 5 s sleep took much longer): the session ran without it, so no byte reached Coral.
        // Waiting for Wi-Fi: iOS holds the tasks on purpose. Neither is a silent server: the 90 s start again.
        if slept > 15 || waitingForWiFi {
            lastByte = now()
            return
        }
        guard now() - lastByte >= Self.idleLimit else { return }
        let items = Set(flights.values.map(\.item))
        Self.log.notice("no byte for \(Int(Self.idleLimit)) s: \(self.flights.count) downloads wait")
        cancelFlights { _ in true }
        failed.formUnion(items)
        live.wake()
    }

    /// One event from the session, in order.
    func handle(_ e: DownloadEvent) async {
        switch e {
        case .progress(let id, let tag, let t):
            guard flights[tag.track]?.id == id else { return }
            let first = flights[tag.track]?.bytes == 0
            flights[tag.track]?.bytes = t.bytes
            if first { updateDownloading() }
            if t.speed > 0 { flights[tag.track]?.speed = t.speed }
            lastByte = now()
            setTransfer()
        case .finished(let id, let tag, let status, let size):
            let current = flights[tag.track]?.id == id
            if current { flights[tag.track] = nil }
            lastByte = now()
            await finished(tag, status: status, size: size, current: current)
            flightsChanged()
            run()
        case .failed(let id, let tag, let cancelled, let message):
            // A task cancelled here was forgotten already; one from before a relaunch has no flight either.
            guard flights[tag.track]?.id == id else { return }
            flights[tag.track] = nil
            flightsChanged()
            if cancelled { return }
            Self.log.error("\(tag.fileName, privacy: .public): \(message, privacy: .public)")
            // Offline or the server went away: stop the item and try again later.
            failed.insert(tag.item)
            live.wake()
        case .allDelivered:
            // The rows of the files that landed are written before iOS suspends Coral again.
            _ = await store?.flush()
            await live.refresh()
            BackgroundEvents.finish()
        }
    }

    /// The server's answer for a file.
    /// `current`: the task is the track's flight (started here or adopted at launch). A file is kept from any task;
    /// an error only counts from the current one. A cancelled or replaced task (its link expired with the others)
    /// would plan the item again, or fail a track whose new task runs.
    func finished(_ tag: DownloadTag, status: Int, size: Int64, current: Bool) async {
        let entry = items.first { $0.id == tag.item }?.entries.first { $0.track.id == tag.track && Self.container($0) == tag.container }
        let wantedElsewhere = items.contains { $0.entries.contains { $0.track.id == tag.track && Self.container($0) == tag.container } }
        guard status == 200 else {
            let title = entry?.track.title ?? tag.track
            Self.log.error("\(title, privacy: .public): HTTP \(status)")
            PlayLog.add("download \(tag.track) “\(title)”: HTTP \(status)")
            guard current else { return }
            guard entry != nil else { return }
            // An expired link (401), or a job or track the server forgot: new links. A new link that is refused soon
            // fails the track, or it would be asked for again and again. Signed out, the item waits for the sign-in.
            let refused = [401, 403, 404, 410].contains(status)
            let isNew = renewed[tag.item].map { date().timeIntervalSince($0) < Self.newLinkAge } ?? false
            guard refused, !isNew || app?.api == nil else { return mark(tag.item, tag.track, error: "HTTP \(status)") }
            await replan(tag.item)
            return
        }
        guard wantedElsewhere else {
            // Removed or stopped while it downloaded: the file goes too.
            store?.send(.deleted([.init(track: tag.track, container: tag.container, size: size)]))
            return
        }
        landed(tag.track, tag.container, size: size)
        Self.log.notice("saved \(tag.fileName, privacy: .public)")
        // An older task brought the file (its link expired, then it finished after all): the track's current task
        // would fetch the same file again.
        if !current { cancelFlights { $0.key == tag.track && $0.value.container == tag.container } }
    }

    /// Plans an item again (its links are refused). Its other tasks hold the same old links: they go, and the new
    /// links start. With nobody signed in there are no new links: the item waits for the next sign-in (`resume`).
    func replan(_ id: String) async {
        guard needsLinks.insert(id).inserted else { return }
        cancelFlights { $0.value.item == id }
        guard app?.api != nil else {
            Self.log.notice("signed out: \(id, privacy: .public) waits for new links")
            failed.insert(id)
            return
        }
        renewed[id] = date()
        await createJob(id)
    }

    /// The item starts over (added again, stopped or removed): earlier refusals don't count.
    func forgetRefusals(_ id: String) {
        needsLinks.remove(id)
        renewed[id] = nil
    }

    /// The requests may use mobile data and Low Data Mode ("Download on mobile data"). On mobile data with it off,
    /// iOS holds the tasks and the Live Activity says "Waiting for Wi-Fi" (the app's own check).
    var mobileAllowed: Bool {
        #if DEBUG
        if let mobileOverride { return mobileOverride }
        #endif
        return app?.settings.downloadOnMobile ?? true
    }


    /// "Download on mobile data" changed: the open tasks are made again with the new setting.
    func mobileChanged() {
        cancelFlights { _ in true }
        run()
    }
}
