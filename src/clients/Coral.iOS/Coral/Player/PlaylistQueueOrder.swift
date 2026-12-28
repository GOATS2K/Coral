import Foundation

/// The queue's order after the playlist it plays was reordered.
enum PlaylistQueueOrder {
    /// Gives each of the playlist's items its entry. An item without one (it came from another device) is paired with
    /// the first copy of its track that no other item has. `order`: the items' ids in the order they were queued.
    static func bind(_ items: [QueueItem], order: [UUID], playlist: String, entries: [PlaylistTrack]) -> [QueueItem] {
        let known = Set(entries.map(\.id))
        let mine = items.filter { $0.playlist == playlist && !$0.auto }
        let taken = Set(mine.compactMap(\.entry)).intersection(known)
        let loose = Dictionary(mine.filter { $0.entry.map(known.contains) != true }.map { ($0.id, $0.track.id) }, uniquingKeysWith: { a, _ in a })
        guard !loose.isEmpty else { return items }
        // Reversed, so popLast gives the first copy.
        var free = Dictionary(grouping: entries.reversed().filter { !taken.contains($0.id) }, by: \.track.id)
        var found: [UUID: String] = [:]
        for id in order { if let track = loose[id] { found[id] = free[track]?.popLast()?.id } }
        return items.map { item in
            guard let entry = found[item.id] else { return item }
            var item = item
            item.entry = entry
            return item
        }
    }

    /// Puts the playlist's items in the playlist's order around the playing one. `rank`: each item's place in the
    /// playlist, nil for an item that isn't from it.
    /// - A track of the playlist plays: what stands above it goes before it, what stands below it comes after it.
    /// - Another track plays: only the items still to come change places. The played ones stay played.
    static func around(_ playing: Int, in items: [QueueItem], rank: [UUID: Int]) -> [QueueItem] {
        let played = Array(items[..<playing]), next = Array(items[(playing + 1)...])
        guard let here = rank[items[playing].id] else {
            return Array(items[...playing]) + fill(next, with: sorted(next, rank), rank)
        }
        let all = sorted(items, rank)
        let above = all.filter { rank[$0.id]! < here }, below = all.filter { rank[$0.id]! > here }
        return fill(played.reversed(), with: above.reversed(), rank).reversed() + [items[playing]] + fill(next, with: below, rank)
    }

    /// All of the playlist's items in the playlist's order. Other items keep their places.
    static func whole(_ items: [QueueItem], rank: [UUID: Int]) -> [QueueItem] { fill(items, with: sorted(items, rank), rank) }

    private static func sorted(_ items: [QueueItem], _ rank: [UUID: Int]) -> [QueueItem] {
        items.filter { rank[$0.id] != nil }.sorted { rank[$0.id]! < rank[$1.id]! }
    }

    /// `part` (nearest to the playing track first) with `tracks` in the playlist's places. The user's own items stay
    /// where they are: first (Play next), last (Add to queue) or between.
    private static func fill(_ part: [QueueItem], with tracks: [QueueItem], _ rank: [UUID: Int]) -> [QueueItem] {
        let end = part.lastIndex { rank[$0.id] != nil }.map { $0 + 1 } ?? part.count
        var tracks = tracks[...]
        let places = part[..<end].compactMap { rank[$0.id] == nil ? $0 : tracks.popFirst() }
        return places + tracks + part[end...]
    }

    /// The hub's moves, one item at a time, that bring `old` into the order `new` (the same ids), as the web's
    /// `movesBetween`. One moved track is one move. `after` nil: to the top.
    static func moves(from old: [UUID], to new: [UUID]) -> [(id: UUID, after: UUID?)] {
        var now = old
        var moves: [(id: UUID, after: UUID?)] = []
        for i in new.indices where now[i] != new[i] {
            // The item here goes down when the right one is just below it, else the right one comes up.
            let id = now[i + 1] == new[i] ? now[i] : new[i]
            let to = new.firstIndex(of: id)!
            let after = to > 0 ? new[to - 1] : nil
            now.removeAll { $0 == id }
            now.insert(id, at: after.map { now.firstIndex(of: $0)! + 1 } ?? 0)
            moves.append((id, after))
        }
        return moves
    }
}

extension Player {
    /// The queue's order by item id, without what autoplay lined up, and the order shuffle off brings back.
    struct QueueOrder: Equatable {
        var queue: [UUID]
        var unshuffled: [UUID]
    }

    /// The queue without the tracks autoplay lined up after the playing one.
    private var settled: [QueueItem] { queue.enumerated().filter { !$0.element.auto || $0.offset <= index ?? -1 }.map(\.element) }
    private var order: QueueOrder { QueueOrder(queue: settled.map(\.id), unshuffled: unshuffled) }

    /// The playlist was reordered: the queue started from it follows, and the playing track plays on. Shuffled, the
    /// queue stays and only the order that shuffle off brings back follows. While another device plays, its queue follows,
    /// but not shuffled: the hub has no command for the order after shuffle off. Gives the queue before and after, or
    /// nil when it doesn't follow.
    func follow(playlist: String, from old: [PlaylistTrack], to new: [PlaylistTrack]) -> (before: QueueOrder, after: QueueOrder)? {
        guard context == .playlist(playlist), !(isRemote && shuffle) else { return nil }
        let before = order
        let bound = PlaylistQueueOrder.bind(queue, order: shuffle ? unshuffled : queue.map(\.id), playlist: playlist, entries: old)
        if bound != queue { queue = bound }
        let place = Dictionary(new.enumerated().map { ($1.id, $0) }, uniquingKeysWith: { a, _ in a })
        var rank: [UUID: Int] = [:]
        for item in queue where item.playlist == playlist && !item.auto { rank[item.id] = item.entry.flatMap { place[$0] } }
        let playing = current?.id
        if shuffle {
            let items = Dictionary(queue.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
            let saved = unshuffled.compactMap { items[$0] }
            // Another track plays: nothing here says what was heard, so the whole order follows.
            let at = saved.firstIndex { $0.id == playing && rank[$0.id] != nil }
            unshuffled = (at.map { PlaylistQueueOrder.around($0, in: saved, rank: rank) } ?? PlaylistQueueOrder.whole(saved, rank: rank)).map(\.id)
            changed?(false)
        } else {
            let items = settled
            let at = items.firstIndex { $0.id == playing }
            arrange(at.map { PlaylistQueueOrder.around($0, in: items, rank: rank) } ?? PlaylistQueueOrder.whole(items, rank: rank))
        }
        return (before, order)
    }

    /// The new order couldn't be saved: the queue goes back to `before`. False when it changed in another way since
    /// `after`, and then it stays.
    func restore(_ before: QueueOrder?, ifStill after: QueueOrder?) -> Bool {
        guard let before, let after, order == after else { return false }
        let items = Dictionary(queue.map { ($0.id, $0) }, uniquingKeysWith: { a, _ in a })
        arrange(before.queue.compactMap { items[$0] })
        unshuffled = before.unshuffled
        changed?(false)
        return true
    }

    /// The playing track plays on, here or on the other device; what mpv plays next is rebuilt. Autoplay's
    /// track goes first and is lined up again after it, so it never plays before the user's tracks.
    private func arrange(_ items: [QueueItem]) {
        let old = settled
        guard items.map(\.id) != old.map(\.id) else { return }
        if isRemote {
            // Without autoplay's tracks: the desktop app ignores a Move that names one.
            let ids = { (some: [QueueItem]) in some.filter { !$0.auto }.map(\.id) }
            for m in PlaylistQueueOrder.moves(from: ids(old), to: ids(items)) {
                _ = send(HubCommand(kind: .Move, itemId: m.id.hub, afterItemId: m.after?.hub))
            }
            // Shown at once: a second move counts from this order.
            let kept = Set(old.map(\.id))
            editQueue { $0 = items + $0.filter { !kept.contains($0.id) } }
            return reseed()
        }
        dropPendingAuto()
        editQueue { $0 = items }
        lineUpAuto()
        reseed()
    }
}
