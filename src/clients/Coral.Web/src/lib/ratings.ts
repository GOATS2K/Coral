import { atom, getDefaultStore, useAtom, useAtomValue } from 'jotai'
import type { Artwork, Track } from '../api/client'
import { showToast } from '../state/toast'
import { contextAtom, currentAtom, interludeAtom } from '../state/atoms'

/** Thumbs up (Like) or down (Dislike) on a recommended track, for the seed it was recommended from. */
export type Rating = 'Up' | 'Down'

// DESIGN STUB (task 318): ratings live in this browser only until the server endpoints land.
const ratingsAtom = atom<Record<string, Rating>>({})

/** The playing track can be rated when it came from More like this, ∞ autoplay or a radio. */
export function usePlayingRating(): { rateable: boolean; rating: Rating | null; rate: (r: Rating | null) => void } {
  const current = useAtomValue(currentAtom)
  const interlude = useAtomValue(interludeAtom)
  const context = useAtomValue(contextAtom)
  const [ratings, setRatings] = useAtom(ratingsAtom)
  const id = current?.track.id
  const rateable = !!id && (!!interlude || !!current?.auto || (context?.kind === 'radio' && context.id !== id))
  const rating = id ? ratings[id] ?? null : null
  const rate = (r: Rating | null) => {
    if (!id) return
    const next = { ...ratings }
    if (r) next[id] = r
    else delete next[id]
    setRatings(next)
  }
  return { rateable, rating, rate }
}

/** A More like this row's rating, for its menu (design stub: this browser only). */
export const rowRating = (trackId: string): Rating | null => getDefaultStore().get(ratingsAtom)[trackId] ?? null

/** Every More like this row's rating, so rows show a filled thumb below 768px (design stub: this browser only). */
export const useRowRatings = () => useAtomValue(ratingsAtom)

/**
 * Rates a More like this row from its menu. The menu closes, so at 768px and wider a toast says what changed.
 * Below 768px there is no toast: the row shows the filled thumb.
 */
export function rateRow(track: Track, r: Rating | null, artwork?: Artwork | null) {
  const store = getDefaultStore()
  const next = { ...store.get(ratingsAtom) }
  if (r) next[track.id] = r
  else delete next[track.id]
  store.set(ratingsAtom, next)
  if (window.innerWidth < 768) return
  showToast({ text: r === 'Up' ? `Coral will recommend more tracks like ${track.title}` : r === 'Down' ? `Coral will recommend fewer tracks like ${track.title}` : 'Rating removed', artwork })
}
