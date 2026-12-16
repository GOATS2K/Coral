import type { Track } from '../api/client'
import type { KeyNotation } from '../state/atoms'

/** The key in one notation: "8A" or "A minor". Empty with no key. */
function keyName(track: Track, notation: KeyNotation): string {
  const key = track.key
  if (!key) return ''
  return notation === 'camelot' ? key.camelot : key.name
}

/** The key as the row shows it: "8A" or "A minor", with "≈" for a key Coral estimated. Empty with no key. */
export function keyText(track: Track, notation: KeyNotation): string {
  const text = keyName(track, notation)
  return text && track.key?.source === 'Estimated' ? `≈ ${text}` : text
}

/** The key for the tooltip and screen readers: "Key 8A" or "Estimated key 8A". Null with no key. */
export function keyLabel(track: Track, notation: KeyNotation): string | null {
  const text = keyName(track, notation)
  if (!text) return null
  return `${track.key?.source === 'Estimated' ? 'Estimated key' : 'Key'} ${text}`
}

/** The track's BPM from its tag, rounded. Null when the file has none. */
export function trackBpm(track: Track): number | null {
  return track.bpm ? Math.round(track.bpm) : null
}
