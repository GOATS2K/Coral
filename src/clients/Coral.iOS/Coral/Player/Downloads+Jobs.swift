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
    func createJob(_ id: String) async {
        guard let api = app?.api, let i = items.first(where: { $0.id == id }) else { return }
        makes += 1
        let n = makes
        let work = Task { await make(i, api) }
        making[n] = work
        await work.value
        making[n] = nil
    }

    private func make(_ i: Item, _ api: CoralAPI) async {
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
            apply(job, to: i.id)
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

    private func apply(_ job: SyncJob, to id: String) {
        apply(jobId: job.id, entries: job.tracks.map { t in
            Entry(track: Track(t.track), container: t.container, size: t.fileSizeInBytes, status: t.status.rawValue, link: t.link, error: t.error)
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
