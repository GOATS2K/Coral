import { atom, getDefaultStore, useAtomValue } from 'jotai'
import { useEffect } from 'react'
import { api, get, type Artwork, type Schemas, type Track } from '../api/client'
import { contextAtom, currentAtom, interludeAtom, userAtom, type PlaybackContext, type QueueItem } from '../state/atoms'
import { showToast } from '../state/toast'

/** Thumbs up (Like) or down (Dislike) on a recommended track, for the seed it was recommended from. */
export type Rating = Schemas['TrackRatingValue']
type Source = Schemas['TrackRatingSource']

/** What a track was recommended from: a seed track (More like this, autoplay, radio) or a playlist. */
export type RateContext = { source: Source } & ({ seedTrackId: string; playlistId?: undefined } | { playlistId: string; seedTrackId?: undefined })

const store = getDefaultStore()
const seedKey = (c: RateContext) => c.seedTrackId ? `t:${c.seedTrackId}` : `p:${c.playlistId}`
const ratingKey = (c: RateContext, trackId: string) => `${seedKey(c)}|${trackId}`

/** The signed-in user's ratings for the seeds loaded so far, by seed and track. */
const ratingsAtom = atom<Record<string, Rating>>({})
/** Seeds whose ratings were asked for, so each loads once per sign-in. */
let loaded = new Set<string>()

// A new user (or sign-out) starts with nothing loaded.
store.sub(userAtom, () => {
  loaded = new Set()
  store.set(ratingsAtom, {})
})

/** Loads one seed's ratings once. Ratings made here meanwhile win over the loaded ones. */
async function load(c: RateContext) {
  const key = seedKey(c)
  if (loaded.has(key)) return
  loaded.add(key)
  try {
    const list = await get(api.GET('/api/recommendations/ratings', { params: { query: c.seedTrackId ? { seedTrackId: c.seedTrackId } : { playlistId: c.playlistId } } }))
    const fromServer = Object.fromEntries((list ?? []).map((r) => [ratingKey(c, r.track.id), r.rating]))
    store.set(ratingsAtom, (all) => ({ ...fromServer, ...all }))
  } catch (e) {
    loaded.delete(key)
    console.info('[ratings] load failed', e)
  }
}

function put(key: string, r: Rating | null) {
  store.set(ratingsAtom, (all) => {
    const next = { ...all }
    if (r) next[key] = r
    else delete next[key]
    return next
  })
}

/** Saves a rating (null clears it). The UI shows it at once and goes back if the server says no. */
async function setRating(track: Track, c: RateContext, r: Rating | null): Promise<boolean> {
  const key = ratingKey(c, track.id)
  const before = store.get(ratingsAtom)[key] ?? null
  put(key, r)
  try {
    const query = c.seedTrackId ? { seedTrackId: c.seedTrackId } : { playlistId: c.playlistId }
    if (r) {
      await get(api.PUT('/api/recommendations/ratings/{trackId}', {
        params: { path: { trackId: track.id } },
        body: { rating: r, source: c.source, seedTrackId: c.seedTrackId ?? null, playlistId: c.playlistId ?? null },
      }))
    } else {
      await get(api.DELETE('/api/recommendations/ratings/{trackId}', { params: { path: { trackId: track.id }, query } }))
    }
    return true
  } catch (e) {
    console.warn('[ratings] save failed', e)
    put(key, before)
    showToast({ text: 'Can’t save your rating. Try again.' })
    return false
  }
}

/**
 * What the playing item was recommended from: a More like this click or an autoplay item (their seed is on the queue
 * item), or a radio (its seed is the context; the seed track itself can't be rated). Null for anything else.
 */
export function playingRateContext(current: QueueItem | null, interlude: QueueItem | null, context: PlaybackContext | null): RateContext | null {
  if (!current) return null
  if (current.seedTrackId && current.seedTrackId !== current.track.id) {
    return { seedTrackId: current.seedTrackId, source: current !== interlude && current.auto ? 'Autoplay' : 'MoreLikeThis' }
  }
  if (context?.kind === 'radio' && current !== interlude && context.id !== current.track.id) return { seedTrackId: context.id, source: 'Radio' }
  return null
}

/** Like / Dislike for the playing track: rateable when it came from More like this, ∞ autoplay or a radio. */
export function usePlayingRating(): { rateable: boolean; rating: Rating | null; rate: (r: Rating | null) => void } {
  const current = useAtomValue(currentAtom)
  const interlude = useAtomValue(interludeAtom)
  const context = useAtomValue(contextAtom)
  const ratings = useAtomValue(ratingsAtom)
  const ctx = playingRateContext(current, interlude, context)
  const key = ctx ? seedKey(ctx) : null
  useEffect(() => { if (ctx) void load(ctx) }, [key]) // eslint-disable-line react-hooks/exhaustive-deps
  if (!ctx || !current) return { rateable: false, rating: null, rate: () => {} }
  return {
    rateable: true,
    rating: ratings[ratingKey(ctx, current.track.id)] ?? null,
    rate: (r) => void setRating(current.track, ctx, r),
  }
}

/** A More like this row's rating, for its menu. */
export const rowRating = (trackId: string, c: RateContext): Rating | null => store.get(ratingsAtom)[ratingKey(c, trackId)] ?? null

/** A list's ratings (loaded for its seed), so rows show a filled thumb below 768px. Null context: none. */
export function useRowRatings(c: RateContext | null): (trackId: string) => Rating | null {
  const ratings = useAtomValue(ratingsAtom)
  const key = c ? seedKey(c) : null
  useEffect(() => { if (c) void load(c) }, [key]) // eslint-disable-line react-hooks/exhaustive-deps
  return (trackId) => c ? ratings[ratingKey(c, trackId)] ?? null : null
}

/**
 * Rates a More like this row from its menu. The menu closes, so at 768px and wider a toast says what changed.
 * Below 768px there is no toast: the row shows the filled thumb.
 */
export async function rateRow(track: Track, r: Rating | null, c: RateContext, artwork?: Artwork | null) {
  const ok = await setRating(track, c, r)
  if (!ok || window.innerWidth < 768) return
  showToast({ text: r === 'Up' ? `Coral will recommend more tracks like ${track.title}` : r === 'Down' ? `Coral will recommend fewer tracks like ${track.title}` : 'Rating removed', artwork })
}
