import { atom, getDefaultStore } from 'jotai'
import type { Track } from '../api/client'
import { currentAtom, positionAtom } from './atoms'

/** One tune of a mix. track: it is in the library. name: known by name only. Neither: ID - ID. */
export interface Tune { key: number; at: number; track?: Track; name?: { artist: string; title: string }; /** Coral isn't sure. */ maybe?: boolean; /** The library's tracks it can be, best first, with the one shown. They stay after the user picks one. */ matches?: Track[]; /** Played over the one before (a double drop): "w/". */ over?: boolean }

export const mixAtom = atom<Track | null>(null)
export const tunesAtom = atom<Tune[]>([])
/** What Coral does with the mix: it waits until it knows the whole library (learning), waits for another mix, looks for the tunes, has finished, or can't read the file. */
export type MixState = 'learning' | 'waiting' | 'searching' | 'ready' | 'failed'
export const mixStateAtom = atom<MixState>('ready')
/** While learning: how many of the library's tracks Coral can find in a mix so far. */
export const learnedAtom = atom({ done: 0, total: 0 })
/** Long tracks Coral takes for a mix, until the user decides. */
export const suggestedMixesAtom = atom<ReadonlySet<string>>(new Set<string>())

/** The tune of the moment, while the mix plays. */
export const tuneNowAtom = atom((get) => {
  const mix = get(mixAtom)
  if (!mix || get(currentAtom)?.track.id !== mix.id) return null
  const at = get(positionAtom)
  return get(tunesAtom).filter((t) => t.at <= at + 0.5).at(-1) ?? null
})

export const tuneText = (t: Tune) =>
  t.track ? { artist: t.track.artists.filter((a) => a.role === 'Main').map((a) => a.name).join(', '), title: t.track.title } : t.name ?? null

/** Where the tunes begin. A tune played over another ("w/") is no step of its own. */
export const tuneStarts = (tunes: Tune[]) => tunes.filter((t) => !t.over).map((t) => t.at)

/**
 * Skip in a mix goes from tune to tune. Next: the next tune's start. Previous: this tune's start, or the one before in
 * its first 3 seconds, as for tracks. Null outside a mix, and past its first or last tune: then the queue moves.
 */
export function skipTo(position: number, step: 1 | -1) {
  const store = getDefaultStore()
  const mix = store.get(mixAtom)
  if (!mix || store.get(currentAtom)?.track.id !== mix.id) return null
  const starts = tuneStarts(store.get(tunesAtom))
  return (step > 0 ? starts.find((s) => s > position + 0.5) : starts.findLast((s) => s <= position - 3)) ?? null
}
