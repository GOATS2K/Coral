import AVFoundation
import MediaPlayer
import Observation
import os
import UIKit

extension Player {
    // MARK: Autoplay

    private var autoOn: Bool { autoplay && repeatMode == .off }

    /// Re-seeds More like this from the last track the user queued, when that changed.
    func reseed() {
        // More like this is about the whole queue: the last 10 tracks the user queued.
        var seen: Set<String> = []
        let seeds = queue.filter { !$0.auto }.map(\.track).reversed().filter { seen.insert($0.id).inserted }.prefix(10)
        let key = seeds.map(\.id).joined(separator: ",")
        guard !seeds.isEmpty, key != seed else { return lineUpAuto() }
        seed = key
        recommendationsShown = 10
        seeding?.cancel()
        let queued = Set(queue.filter { !$0.auto }.map(\.track.id))
        seeding = Task { [weak self] in
            guard let self, let api = self.app?.api else { return }
            let bySeed = await withTaskGroup(of: (String, [Track]).self) { group in
                for t in seeds {
                    group.addTask {
                        let recs = (try? await api.run { try await $0.recommendationsForTrack(path: .init(trackId: t.id)).ok.body.json }) ?? []
                        return (t.id, Track.moreLikeThis(recs, for: t))
                    }
                }
                var bySeed: [String: [Track]] = [:]
                for await (id, list) in group { bySeed[id] = list }
                return bySeed
            }
            guard !Task.isCancelled, self.seed == key else { return }
            let lists = seeds.compactMap { bySeed[$0.id] }
            self.recommendationSeeds = Self.bestSeeds(seeds.filter { bySeed[$0.id] != nil }.map(\.id), lists)
            // The shared tracks first, then the rest of every seed's recommendations, ranked the same
            // way (how many seeds have it, then summed rank), without duplicates, up to 90.
            var ranked = Track.shared(lists)
            var ids = Set(ranked.map(\.id))
            for t in Track.ranked(lists) where ids.insert(t.id).inserted { ranked.append(t) }
            let merged = Array(ranked.filter { !queued.contains($0.id) && (!self.played.contains($0.id) || $0.id == self.current?.track.id) }
                .prefix(Self.recommendationsMax))
            Log.player.info("More like this from \(seeds.count, privacy: .public) tracks: \(lists.map(\.count), privacy: .public) → \(merged.count, privacy: .public)")
            self.recommendations = merged
            self.recommendationsLoaded = true
            self.lineUpAuto()
        }
    }

    /// On the last queued track (or an autoplayed one), put the next recommendation after it so it plays (and
    /// preloads) like any other next track. When the list runs out, seed again from the track that's playing.
    func lineUpAuto() {
        if similarRun { return lineUpSimilar() }
        guard !isRemote, autoOn, let i = index, i == queue.count - 1 else { return }
        if let t = recommendations.first(where: { !played.contains($0.id) && $0.id != queue[i].track.id }) {
            var item = QueueItem(track: t, artwork: app?.catalog.artwork(t.album.id), auto: true)
            item.seedTrackId = recommendationSeeds[t.id]
            queue.append(item)
            if !loaded.isEmpty { refreshNext() }
        } else if recommendationsLoaded, seed != queue[i].track.id {
            // Ran out: more like what's playing now.
            let now = queue[i].track
            seed = now.id
            seeding = Task { [weak self] in
                guard let self, let api = self.app?.api else { return }
                let recs = (try? await api.run { try await $0.recommendationsForTrack(path: .init(trackId: now.id)).ok.body.json }) ?? []
                guard !Task.isCancelled, self.seed == now.id else { return }
                let fresh = Track.moreLikeThis(recs, for: now).filter { r in !self.played.contains(r.id) && !self.recommendations.contains { $0.id == r.id } }
                guard !fresh.isEmpty else { return }
                for r in fresh { self.recommendationSeeds[r.id] = now.id }
                self.recommendations += fresh
                self.lineUpAuto()
            }
        }
    }

    /// During a More like this run: put the next recommendation right after the playing track, ahead of Up next, so
    /// it plays (and preloads) next. With none left, or repeat on, the run ends and Up next carries on.
    private func lineUpSimilar() {
        guard !isRemote, let i = index else { return }
        guard repeatMode == .off else { similarRun = false; dropPendingAuto(); return refreshNext() }
        guard queue[i].auto else { similarRun = false; return lineUpAuto() }
        if i + 1 < queue.count, queue[i + 1].auto { return }
        let lined = Set(queue.map(\.track.id))
        guard let t = recommendations.first(where: { !played.contains($0.id) && !lined.contains($0.id) }) else {
            // Still loading: the next call lines one up.
            if recommendationsLoaded { similarRun = false; lineUpAuto() }
            return
        }
        var item = QueueItem(track: t, artwork: app?.catalog.artwork(t.album.id), auto: true)
        item.seedTrackId = recommendationSeeds[t.id]
        queue.insert(item, at: i + 1)
        refreshNext()
    }

    /// Which seed each recommendation came from: the one whose list ranks it highest. `seeds` and `lists` go
    /// together, newest seed first, so a tie goes to the newest.
    static func bestSeeds(_ seeds: [String], _ lists: [[Track]]) -> [String: String] {
        var best: [String: (seed: String, rank: Int)] = [:]
        for (seed, list) in zip(seeds, lists) {
            for (rank, t) in list.enumerated() where best[t.id].map({ rank < $0.rank }) ?? true {
                best[t.id] = (seed, rank)
            }
        }
        return best.mapValues(\.seed)
    }

    /// Autoplay was switched off, or repeat on: take back what autoplay lined up.
    func autoChanged() {
        if autoOn || similarRun { lineUpAuto() } else { dropPendingAuto(); refreshNext() }
    }

    /// Removes autoplayed tracks that haven't played yet.
    func dropPendingAuto() {
        guard let i = index else { return }
        let before = queue.count
        queue = queue.enumerated().filter { $0.offset <= i || !$0.element.auto }.map(\.element)
        if queue.count != before { loaded = loaded.filter { $0 < queue.count } }
    }
}
