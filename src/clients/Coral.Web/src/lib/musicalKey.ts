import type { Track } from '../api/client'
import type { KeyNotation } from '../state/atoms'

/** The key as the row shows it: "8A" or "A minor", with "≈" for a key Coral estimated. Empty with no key. */
export function keyText(track: Track, notation: KeyNotation): string {
  const key = track.key
  if (!key) return ''
  const text = notation === 'camelot' ? key.camelot : key.name
  return key.source === 'Estimated' ? `≈ ${text}` : text
}
