import { getDefaultStore } from 'jotai'
import { api, get, type Artwork, type Schemas, type Track } from '../api/client'
import { excludedChanged, keys, queryClient } from '../api/queries'
import * as engine from '../player/engine'
import { indexAtom, moreLikeThisAtom, queueAtom } from '../state/atoms'
import { showToast } from '../state/toast'

const store = getDefaultStore()
type Excluded = Schemas['ExcludedTrackDto']

/** The signed-in user's tracks hidden from recommendations: the shell's query (loaded once after sign-in). */
export const isExcluded = (trackId: string) =>
  (queryClient.getQueryData<Excluded[]>(keys.excluded) ?? []).some((e) => e.track.id === trackId)

/** Menus, Settings and More like this agree at once; the list loads again from the server on its next open. */
function mark(track: Track, on: boolean, artwork?: Artwork | null) {
  queryClient.setQueryData<Excluded[]>(keys.excluded, (list = []) => on
    ? [{ track, artworks: artwork ?? undefined, excludedAt: new Date().toISOString() }, ...list.filter((e) => e.track.id !== track.id)]
    : list.filter((e) => e.track.id !== track.id))
  void excludedChanged()
}

/** Leaves the track out of More like this at once, and drops its autoplay items that haven't played yet. */
function dropFromRecommendations(trackId: string) {
  store.set(moreLikeThisAtom, (recs) => recs.filter((t) => t.id !== trackId))
  const index = store.get(indexAtom)
  const drop = store.get(queueAtom).filter((q, i) => i > index && q.auto && q.track.id === trackId).map((q) => q.key)
  if (drop.length) engine.removeManyFromQueue(drop)
}

async function exclude(track: Track, artwork?: Artwork | null) {
  await get(api.PUT('/api/recommendations/excluded-tracks/{trackId}', { params: { path: { trackId: track.id } } }))
  mark(track, true, artwork)
  dropFromRecommendations(track.id)
}

async function include(track: Track) {
  await get(api.DELETE('/api/recommendations/excluded-tracks/{trackId}', { params: { path: { trackId: track.id } } }))
  mark(track, false)
}

/** "Don't recommend this track", then the toast with Undo. */
export async function hideFromRecommendations(track: Track, artwork?: Artwork | null) {
  try {
    await exclude(track, artwork)
    showToast({ text: 'Hidden from recommendations', artwork, undo: () => void include(track).catch((e: unknown) => console.warn('[recommendations] undo', e)) })
  } catch (e) {
    console.warn('[recommendations] hide', e)
  }
}

/** "Recommend this track again" (menu) or "Recommend again" (Settings), then the toast with Undo. */
export async function recommendAgain(track: Track, artwork?: Artwork | null) {
  try {
    await include(track)
    showToast({ text: 'Recommended again', artwork, undo: () => void exclude(track, artwork).catch((e: unknown) => console.warn('[recommendations] undo', e)) })
  } catch (e) {
    console.warn('[recommendations] recommend again', e)
  }
}
