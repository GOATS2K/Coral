import type { PlaybackCommand } from './types'

/**
 * Where a PlayTracks command starts in its `tracks`. `startIndex` counts in `trackIds`; the server leaves the tracks
 * it doesn't have out of `tracks`, so the missing ids before it are skipped. Counted by place, since a track can be
 * there twice. The first track when the chosen one is missing or the index is outside the list, as on Desktop.
 */
export function startInTracks({ trackIds, tracks, startIndex }: Pick<PlaybackCommand, 'trackIds' | 'tracks' | 'startIndex'>): number {
  const ids = trackIds ?? []
  const start = startIndex ?? 0
  const known = new Set((tracks ?? []).map((t) => t.id))
  return known.has(ids[start]) ? ids.slice(0, start).filter((id) => known.has(id)).length : 0
}
