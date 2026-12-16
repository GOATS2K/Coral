import type { Track } from '../api/client'
import type { KeyNotation } from '../state/atoms'

/** The key as the row shows it: "8A" or "A minor", with "≈" for a key Coral estimated. Empty with no key. */
export function keyText(track: Track, notation: KeyNotation): string {
  const key = track.key
  if (!key) return ''
  const text = notation === 'camelot' ? key.camelot : key.name
  return key.source === 'Estimated' ? `≈ ${text}` : text
}

/** The track's BPM from its tag, rounded. Null when the file has none. */
// Design: the DTO has no bpm yet (plan: the server adds `Bpm`); this reads it until the client is regenerated.
export function trackBpm(track: Track): number | null {
  const bpm = (track as { bpm?: number | null }).bpm
  return bpm ? Math.round(bpm) : null
}
