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

/** The track's BPM, from its tag or estimated, rounded. Null when unknown. */
export function trackBpm(track: Track): number | null {
  return track.bpm ? Math.round(track.bpm) : null
}

/** Whether Coral estimated the BPM (no BPM tag). */
export const bpmEstimated = (track: Track) => track.bpmSource === 'Estimated'

/** The BPM as rows show it: "174 BPM", or "≈ 174 BPM" for an estimate. Empty when unknown. */
export function bpmText(track: Track): string {
  const bpm = trackBpm(track)
  if (!bpm) return ''
  return bpmEstimated(track) ? `≈ ${bpm} BPM` : `${bpm} BPM`
}

/** The BPM for screen readers: "174 BPM" or "Estimated 174 BPM". Null when unknown. */
export function bpmLabel(track: Track): string | null {
  const bpm = trackBpm(track)
  if (!bpm) return null
  return bpmEstimated(track) ? `Estimated ${bpm} BPM` : `${bpm} BPM`
}

/** A 1 to 9 value (valence or energy) as a percent of its scale: 1 is 0 %, 9 is 100 %. */
export function valenceEnergyPercent(value: number): number {
  return Math.round(Math.min(Math.max((value - 1) / 8, 0), 1) * 100)
}
