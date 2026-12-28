/**
 * The queue's order after the playlist it was started from is reordered, as in the desktop app (PlaylistOrder.cs).
 * "The playlist's tracks" are the entries played from it; all others (Play next, Add to queue, autoplay) are "other entries".
 * No Jotai or DOM imports, so the unit tests can load it.
 */
export interface QueueEntry {
  key: string
  track: { id: string }
  auto?: boolean
  added?: boolean
  playlistId?: string | null
  entryId?: string
}
export interface PlaylistEntry { id: string; track: { id: string } }

/** Gives each of the playlist's tracks its playlist entry: the first free one with the same track, in `entries`' order. */
export function matchEntries<T extends QueueEntry>(items: readonly T[], playlistId: string, entries: readonly PlaylistEntry[]): T[] {
  const taken = new Set(items.map((q) => q.entryId))
  const free = entries.filter((e) => !taken.has(e.id))
  return items.map((q) => {
    if (q.playlistId !== playlistId || q.entryId || q.auto || q.added) return q
    const at = free.findIndex((e) => e.track.id === q.track.id)
    return at < 0 ? q : { ...q, entryId: free.splice(at, 1)[0].id }
  })
}

/**
 * The playlist's tracks in the playlist's order. While one of them plays, those above it come before it and those below
 * it after it. While another entry plays, the tracks to come and the played ones are ordered on their own. Other
 * entries stay on their side of the playing one.
 */
export function arrange<T extends QueueEntry>(items: readonly T[], playing: string | undefined, entries: readonly PlaylistEntry[]): T[] {
  const rank = new Map(entries.map((e, i) => [e.id, i]))
  const rankOf = (q: T) => q.entryId === undefined ? undefined : rank.get(q.entryId)
  const inOrder = (some: readonly T[]) => some.filter((q) => rankOf(q) !== undefined).sort((a, b) => rankOf(a)! - rankOf(b)!)

  // The other entries of this side among its new tracks. Those first on their side stay first; the rest keep the
  // number of playlist tracks behind them, so the last stay last.
  const fill = (side: readonly T[], tracks: T[]) => {
    const before = inOrder(side).length
    const out: T[] = []
    let passed = 0
    let next = 0
    for (const q of side) {
      if (rankOf(q) !== undefined) { passed++; continue }
      const place = passed ? Math.max(0, tracks.length - (before - passed)) : 0
      while (next < place) out.push(tracks[next++])
      out.push(q)
    }
    return [...out, ...tracks.slice(next)]
  }

  const at = items.findIndex((q) => q.key === playing)
  if (at < 0) return fill(items, inOrder(items))
  const played = items.slice(0, at)
  const coming = items.slice(at + 1)
  const all = inOrder(items)
  const place = all.indexOf(items[at])
  return [
    ...fill(played, place < 0 ? inOrder(played) : all.slice(0, place)),
    items[at],
    ...fill(coming, place < 0 ? inOrder(coming) : all.slice(place + 1)),
  ]
}

export interface QueueMove { key: string; after: string | null }

/** The moves, one entry at a time, that bring `from` into the order `to` (the same keys). One moved track is one move. */
export function movesBetween(from: readonly string[], to: readonly string[]): QueueMove[] {
  const now = [...from]
  const moves: QueueMove[] = []
  for (let i = 0; i < to.length; i++) {
    if (now[i] === to[i]) continue
    // The entry here goes down when the right one is just below it, else the right one comes up
    const key = now[i + 1] === to[i] ? now[i] : to[i]
    const after = to[to.indexOf(key) - 1] ?? null
    now.splice(now.indexOf(key), 1)
    now.splice(after === null ? 0 : now.indexOf(after) + 1, 0, key)
    moves.push({ key, after })
  }
  return moves
}
