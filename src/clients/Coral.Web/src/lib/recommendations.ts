import { atom, getDefaultStore } from 'jotai'
import { api, get, type Artwork, type Track } from '../api/client'
import * as engine from '../player/engine'
import { indexAtom, moreLikeThisAtom, queueAtom } from '../state/atoms'
import { showToast } from '../state/toast'

/** Round W22: the signed-in user's tracks hidden from recommendations, by id (loaded once after sign-in). */
export const excludedTrackIdsAtom = atom(new Set<string>())
/** Bumped on every change, so Settings › Hidden from recommendations reloads its list. */
export const excludedVersionAtom = atom(0)

const store = getDefaultStore()

export async function loadExcludedTracks() {
  try {
    const list = (await get(api.GET('/api/recommendations/excluded-tracks'))) ?? []
    store.set(excludedTrackIdsAtom, new Set(list.map((e) => e.track.id)))
  } catch (e) {
    console.warn('[recommendations] excluded tracks', e)
  }
}

export const isExcluded = (trackId: string) => store.get(excludedTrackIdsAtom).has(trackId)

function mark(trackId: string, on: boolean) {
  store.set(excludedTrackIdsAtom, (s) => {
    const next = new Set(s)
    if (on) next.add(trackId)
    else next.delete(trackId)
    return next
  })
  store.set(excludedVersionAtom, (v) => v + 1)
}

/** Leaves the track out of More like this at once, and drops its autoplay items that haven't played yet. */
function dropFromRecommendations(trackId: string) {
  store.set(moreLikeThisAtom, (recs) => recs.filter((t) => t.id !== trackId))
  const index = store.get(indexAtom)
  const keys = store.get(queueAtom).filter((q, i) => i > index && q.auto && q.track.id === trackId).map((q) => q.key)
  if (keys.length) engine.removeManyFromQueue(keys)
}

async function exclude(track: Track) {
  await get(api.PUT('/api/recommendations/excluded-tracks/{trackId}', { params: { path: { trackId: track.id } } }))
  mark(track.id, true)
  dropFromRecommendations(track.id)
}

async function include(track: Track) {
  await get(api.DELETE('/api/recommendations/excluded-tracks/{trackId}', { params: { path: { trackId: track.id } } }))
  mark(track.id, false)
}

/** "Don't recommend this track", then the toast with Undo. */
export async function hideFromRecommendations(track: Track, artwork?: Artwork | null) {
  try {
    await exclude(track)
    showToast({ text: 'Hidden from recommendations', artwork, undo: () => void include(track).catch((e: unknown) => console.warn('[recommendations] undo', e)) })
  } catch (e) {
    console.warn('[recommendations] hide', e)
  }
}

/** "Recommend this track again" (menu) or "Recommend again" (Settings), then the toast with Undo. */
export async function recommendAgain(track: Track, artwork?: Artwork | null) {
  try {
    await include(track)
    showToast({ text: 'Recommended again', artwork, undo: () => void exclude(track).catch((e: unknown) => console.warn('[recommendations] undo', e)) })
  } catch (e) {
    console.warn('[recommendations] recommend again', e)
  }
}
