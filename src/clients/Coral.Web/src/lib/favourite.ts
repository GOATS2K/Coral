import { atom, getDefaultStore, useAtomValue } from 'jotai'
import { api } from '../api/client'
import { favouritesChanged } from '../api/queries'

export type FavouriteKind = 'track' | 'album' | 'artist'

/** Favourite changes made in this session, so every heart and menu agrees (the DTOs carry the starting value). */
export const favouritesAtom = atom(new Map<string, boolean>())
const store = getDefaultStore()
const key = (kind: FavouriteKind, id: string) => `${kind}:${id}`

export function isFavourite(kind: FavouriteKind, id: string, initial: boolean) {
  return store.get(favouritesAtom).get(key(kind, id)) ?? initial
}

function call(kind: FavouriteKind, id: string, on: boolean) {
  if (kind === 'track') {
    const params = { params: { path: { trackId: id } } }
    return on ? api.POST('/api/favorites/tracks/{trackId}', params) : api.DELETE('/api/favorites/tracks/{trackId}', params)
  }
  if (kind === 'album') {
    const params = { params: { path: { albumId: id } } }
    return on ? api.POST('/api/favorites/albums/{albumId}', params) : api.DELETE('/api/favorites/albums/{albumId}', params)
  }
  const params = { params: { path: { artistId: id } } }
  return on ? api.POST('/api/favorites/artists/{artistId}', params) : api.DELETE('/api/favorites/artists/{artistId}', params)
}

/** Optimistic: flips at once, flips back if the server refuses. */
export async function setFavourite(kind: FavouriteKind, id: string, on: boolean) {
  const set = (v: boolean) => store.set(favouritesAtom, (m) => new Map(m).set(key(kind, id), v))
  set(on)
  try {
    await call(kind, id, on)
  } catch (e) {
    console.warn('[favourite] failed', e)
    set(!on)
  }
  // Favourites, its tabs and the counts on Playlists show the change.
  void favouritesChanged()
}

export function useFavouriteOf(kind: FavouriteKind, id: string | undefined, initial: boolean) {
  const map = useAtomValue(favouritesAtom)
  const on = id ? map.get(key(kind, id)) ?? initial : false
  return [on, () => id ? setFavourite(kind, id, !on) : Promise.resolve()] as const
}

/** The playing track's heart. */
export function useFavourite(trackId: string | undefined, initial: boolean) {
  return useFavouriteOf('track', trackId, initial)
}
