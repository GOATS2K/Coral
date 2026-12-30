import { atom, getDefaultStore } from 'jotai'
import { createContext } from 'react'
import type { Track } from '../api/client'

/** What the Tracks page shows: tracks in these keys and this tempo. `seed` is the tune they should mix with. */
export type MixFilter = { seed: Track | null; keys: string[]; from: number | null; to: number | null; spread: number | null }
export const noFilter: MixFilter = { seed: null, keys: [], from: null, to: null, spread: null }
export const mixFilterAtom = atom<MixFilter>(noFilter)
export const isFiltered = (f: MixFilter) => !!f.seed || f.keys.length > 0 || f.from !== null || f.to !== null

/** The key itself, one and two steps up, one step down, and its relative: the keys that mix with it on the Camelot wheel. */
export function mixingKeys(camelot: string): string[] {
  const n = parseInt(camelot), side = camelot.slice(-1)
  return [camelot, `${n % 12 + 1}${side}`, `${(n + 1) % 12 + 1}${side}`, `${(n + 10) % 12 + 1}${side}`, `${n}${side === 'A' ? 'B' : 'A'}`]
}

const tenth = (v: number) => Math.round(v * 10) / 10
/** The tempos a pitch fader reaches from the tune: ± this many percent. */
export const reach = (bpm: number, spread: number | null) =>
  spread === null ? { from: null, to: null } : { from: tenth(bpm * (1 - spread / 100)), to: tenth(bpm * (1 + spread / 100)) }

/** Shows the tunes that mix with this one: its key and the ones around it, and ±4 % of its tempo. */
export function startFrom(t: Track) {
  const spread = t.bpm ? 4 : null
  getDefaultStore().set(mixFilterAtom, { seed: t, keys: t.key ? mixingKeys(t.key.camelot) : [], spread, ...(t.bpm ? reach(t.bpm, spread) : { from: null, to: null }) })
}

/** The Tracks page shows the key and BPM columns while it filters or sorts by them, whatever Settings says. */
export const MixColumns = createContext(false)
