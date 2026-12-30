import { getDefaultStore } from 'jotai'
import { api, get, type SimpleAlbum, type Track } from '../api/client'
import { albumsAtom } from '../state/atoms'
import { andList } from './format'

const store = getDefaultStore()

/** Every album, for covers by id. The shell's query runs it, so a finished scan fills the lookup again. */
export async function loadAlbums() {
  const all = (await get(api.GET('/api/albums/all'))) ?? []
  store.set(albumsAtom, new Map(all.map((a) => [a.id, a])))
  return all
}

/**
 * Adds albums we've seen elsewhere (search, pages) so their covers are known. Most of those answers leave out
 * modifiedAt, so a known album keeps its own: Recently modified sorts by it.
 */
export function rememberAlbums(albums: SimpleAlbum[]) {
  const map = store.get(albumsAtom)
  if (albums.every((a) => map.has(a.id))) return
  const next = new Map(map)
  for (const a of albums) next.set(a.id, { ...a, modifiedAt: a.modifiedAt ?? map.get(a.id)?.modifiedAt })
  store.set(albumsAtom, next)
}

export function trackArtwork(t: Track, albums: Map<string, SimpleAlbum>) {
  if ('artworks' in t.album) return t.album.artworks ?? undefined
  return albums.get(t.album.id)?.artworks ?? undefined
}

/** Main artists for a track's subtitle ("Lenzman", "LSB & DRS"). */
export function trackArtists(t: Track) {
  const main = t.artists.filter((a) => a.role === 'Main')
  return andList((main.length ? main : t.artists).map((a) => a.name))
}

/** For loaders: remembers the albums and passes them on. */
export function remember<T extends SimpleAlbum[] | undefined>(albums: T): T {
  if (albums) rememberAlbums(albums)
  return albums
}
