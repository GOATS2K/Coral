import Foundation

/// R20Playback "Load ahead": downloads the next few songs to disk before they play, so a patchy connection doesn't
/// stall them. Only whole files can be fetched ahead today (Original quality). Transcoded streams are HLS that the
/// server encodes as they're played; those will come ahead once the app moves to GetStream's file delivery.
@MainActor
final class Prefetch {
    private let dir: URL = {
        let d = FileManager.default.urls(for: .cachesDirectory, in: .userDomainMask)[0].appending(path: "Prefetch", directoryHint: .isDirectory)
        try? FileManager.default.createDirectory(at: d, withIntermediateDirectories: true)
        return d
    }()
    private var running: [String: Task<Void, Never>] = [:]

    private func file(_ id: String) -> URL { dir.appending(path: id) }

    /// The downloaded copy of a song, if it's complete.
    func local(_ id: String) -> URL? {
        let f = file(id)
        return running[id] == nil && FileManager.default.fileExists(atPath: f.path) ? f : nil
    }

    /// Keep exactly these tracks: start what's missing, cancel and delete the rest. `playing` is never deleted:
    /// mpv may be opening its file right now (deleting it made the track fail with "loading failed").
    func keep(_ wanted: [(id: String, url: () async -> URL?)], playing: String? = nil) {
        let ids = Set(wanted.map(\.id) + [playing].compactMap { $0 })
        for (id, t) in running where !ids.contains(id) { t.cancel(); running[id] = nil }
        for name in (try? FileManager.default.contentsOfDirectory(atPath: dir.path)) ?? [] where !ids.contains(name) {
            try? FileManager.default.removeItem(at: file(name))
        }
        for w in wanted where running[w.id] == nil && local(w.id) == nil {
            let dest = file(w.id)
            running[w.id] = Task { [weak self] in
                defer { self?.running[w.id] = nil }
                guard let url = await w.url(), !Task.isCancelled,
                      let (tmp, resp) = try? await NetworkLimits.prefetch.download(from: url),
                      (resp as? HTTPURLResponse)?.statusCode == 200, !Task.isCancelled else { return }
                try? FileManager.default.removeItem(at: dest)
                try? FileManager.default.moveItem(at: tmp, to: dest)
                console("prefetched \(w.id)")
            }
        }
    }

    func clear() { keep([]) }

    private func console(_ s: String) { print("[Prefetch] \(s)") }
}
