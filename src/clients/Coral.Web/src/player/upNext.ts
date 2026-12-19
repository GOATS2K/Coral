/**
 * The entries that play after the current one when it ends by itself, in order: the same rules as the engine's
 * next(true). The prefetcher and the gapless pipeline both read it, so they agree on what comes next.
 * No Jotai or DOM imports, so the unit tests can load it.
 */
export type Repeat = 'off' | 'all' | 'one'

export function upNext<T>(queue: readonly T[], index: number, interlude: T | null, repeat: Repeat, count: number): T[] {
  const out: T[] = []
  if (count <= 0 || !queue.length) return out
  // Repeat one plays the current entry again; an interlude is never repeated, the queue carries on after it.
  if (!interlude && repeat === 'one') {
    const current = queue[index]
    return current === undefined ? out : Array.from({ length: count }, () => current)
  }
  let i = index
  for (let step = 0; step < queue.length && out.length < count; step++) {
    i++
    if (i >= queue.length) {
      if (repeat !== 'all') break
      i = 0
    }
    out.push(queue[i])
    // After the first step the repeat-one rule applies to the entry that is then playing.
    if (repeat === 'one') {
      while (out.length < count) out.push(queue[i])
    }
  }
  return out
}
