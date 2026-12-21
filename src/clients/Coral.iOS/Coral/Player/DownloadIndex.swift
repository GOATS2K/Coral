import Foundation

// What's on the phone and each download's counts, worked out from the downloads and their files. Pure functions and
// value types, so tests drive them with fake data.

extension Downloads {
    /// What's on the phone, built in one pass over the downloads: each track's file and container, the albums and
    /// artists with a downloaded track, and the downloaded tracks once each, in download order. A second pass gives
    /// each item's counts and bytes, and the queue and lists.
    struct LocalIndex {
        /// The container of each track's file on the phone ("audio" when the server gave none).
        var containers: [String: String] = [:]
        var albums: Set<String> = []
        var tracks: [Track] = []
        var artists: Set<String> = []
        var summaries: [String: Summary] = [:]
        var queue: [Item] = []
        var downloading: [Item] = []
        var done: [Item] = []
    }

    /// An item's counts and bytes, without the file in flight.
    struct Summary {
        var counts: Counts
        var bytesOnPhone: Int64
        var bytesTotal: Int64
        var tracks: Set<String>
    }

    /// `onPhone(track, container)`: whether that file is in the Downloads folder.
    nonisolated static func index(_ items: [Item], onPhone: (String, String) -> Bool) -> LocalIndex {
        var x = LocalIndex()
        for i in items {
            for e in i.entries where x.containers[e.track.id] == nil {
                guard onPhone(e.track.id, container(e)) else { continue }
                x.containers[e.track.id] = container(e)
                x.albums.insert(e.track.album.id)
                x.tracks.append(e.track)
                x.artists.formUnion(e.track.artists.map(\.id))
            }
        }
        for i in items {
            let s = summary(i, containers: x.containers)
            x.summaries[i.id] = s
            if s.counts.complete { x.done.append(i) } else { x.downloading.append(i) }
        }
        x.queue = items.reversed().filter { i in
            i.jobId == nil || i.entries.contains { !onDisk($0, x.containers) && $0.status != "Failed" && $0.status != "Unavailable" && $0.error == nil }
        }
        return x
    }

    nonisolated static func container(_ e: Entry) -> String { e.container ?? "audio" }

    /// The entry's own file is the one on the phone for its track.
    nonisolated static func onDisk(_ e: Entry, _ containers: [String: String]) -> Bool {
        containers[e.track.id] == container(e)
    }

    nonisolated static func summary(_ i: Item, containers: [String: String]) -> Summary {
        var s = Summary(counts: Counts(total: i.entries.count), bytesOnPhone: 0, bytesTotal: 0, tracks: [])
        for e in i.entries {
            s.tracks.insert(e.track.id)
            s.bytesTotal += e.size ?? 0
            if onDisk(e, containers) { s.counts.done += 1; s.bytesOnPhone += e.size ?? 0; continue }
            switch e.status {
            case "Failed", "Unavailable": s.counts.failed += 1
            case "Queued", "Transcoding": s.counts.preparing += 1
            default: break
            }
        }
        return s
    }

    /// An item's tracks by state. Changes once per file at most, so lists and menus can read it.
    struct Counts: Equatable {
        var done = 0
        var total = 0
        /// Tracks the server is still transcoding (or hasn't started).
        var preparing = 0
        var failed = 0
        var complete: Bool { done == total && total > 0 }
    }

    struct Progress {
        var done: Int
        var total: Int
        var bytesDone: Int64
        var bytesTotal: Int64
        /// Tracks the server is still transcoding (or hasn't started).
        var preparing: Int
        var failed: Int
        var complete: Bool { done == total && total > 0 }
        var fraction: Double { bytesTotal > 0 ? min(1, Double(bytesDone) / Double(bytesTotal)) : total > 0 ? Double(done) / Double(total) : 0 }
    }
}
