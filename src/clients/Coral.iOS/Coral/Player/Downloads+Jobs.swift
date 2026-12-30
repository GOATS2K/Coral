import Foundation
import os

// The server's sync jobs: one per download. A job lists the tracks with their links, and the server makes the
// transcodes it needs.

extension Downloads {
    /// The jobs left on the server when everything is deleted.
    struct ServerJobs {
        var ids: [String]
        /// Requests for a job that aren't answered yet. Each cancels its own job when it finds its download gone.
        var making: [Task<Void, Never>]
    }

    /// Plans the item on the server and takes the tracks' links and sizes from the job.
    /// Tracks that failed stay failed, unless it is a `retry`: another track's new links don't start them again.
    func createJob(_ id: String, retry: Bool = false) async {
        guard let api = app?.api, let i = items.first(where: { $0.id == id }) else { return }
        makes += 1
        let n = makes
        let work = Task { await make(i, api, retry: retry) }
        making[n] = work
        await work.value
        making[n] = nil
    }

    private func make(_ i: Item, _ api: CoralAPI, retry: Bool) async {
        // The same download: one of the same album added later has its own job.
        func listed() -> Bool { items.contains { $0.id == i.id && $0.added == i.added } }
        do {
            let job: SyncJob = try await api.run { c in
                switch i.scope {
                case .album: try await c.syncAlbum(path: .init(albumId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .playlist: try await c.syncPlaylist(path: .init(playlistId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .artist: try await c.syncArtist(path: .init(artistId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                case .track: try await c.syncTrack(path: .init(trackId: i.scopeId), query: .init(quality: i.quality)).created.body.json
                }
            }
            guard listed() else {
                // Removed while the server made the job. With the session that asked for it: the user may have signed out.
                _ = try? await api.run { try await $0.cancelSyncJob(path: .init(syncJobId: job.id)) }
                return
            }
            let old = items.first { $0.id == i.id }?.jobId
            apply(job, to: i.id, retry: retry)
            Task { await app?.modifiedOrder.refresh() }
            // After the new job: transcodes both need go on.
            if let old, old != job.id { cancelJob(old) }
            failed.remove(i.id)
        } catch {
            Self.log.error("job for \(i.title, privacy: .public) failed: \(error.localizedDescription, privacy: .public)")
            guard listed() else { return }
            // Another session is signed in by now: it asks for its own job.
            if let current = app?.api, current !== api { return }
            failed.insert(i.id)
        }
        run()
    }

    private func apply(_ job: SyncJob, to id: String, retry: Bool) {
        let failed = retry ? [] : items.first { $0.id == id }?.entries.filter { $0.status == "Failed" } ?? []
        let errors = Dictionary(failed.map { ($0.track.id, $0.error) }, uniquingKeysWith: { a, _ in a })
        apply(jobId: job.id, entries: job.tracks.map { t in
            var e = Entry(track: Track(t.track), container: t.container, size: t.fileSizeInBytes, status: t.status.rawValue, link: t.link, error: t.error)
            if let error = errors[e.track.id] { (e.status, e.error) = ("Failed", error) }
            return e
        }, to: id)
    }

    func cancelJob(_ i: Item) {
        if let job = i.jobId { cancelJob(job) }
    }

    func cancelJob(_ job: String) {
        guard let api = app?.api else { return }
        Task { _ = try? await api.run { try await $0.cancelSyncJob(path: .init(syncJobId: job)) } }
    }
}
