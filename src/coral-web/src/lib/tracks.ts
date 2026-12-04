import { api, get, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from './albums'

/**
 * Album order (user ruling 2026-12-04): disc number, then track number; a track with no track number (0) falls back to
 * its index in the album. Until the API serves its own sort field.
 */
export function albumOrder<T extends Pick<Track, 'discNumber' | 'trackNumber'>>(tracks: T[]): T[] {
  return tracks
    .map((t, i) => ({ t, i, n: t.trackNumber || i + 1 }))
    .sort((x, y) => x.t.discNumber - y.t.discNumber || x.n - y.n || x.i - y.i)
    .map((x) => x.t)
}
export const newestFirst = (a: SimpleAlbum[]) => [...a].sort((x, y) => (y.releaseYear || 0) - (x.releaseYear || 0) || y.createdAt.localeCompare(x.createdAt))

/** An album's tracks in disc and track order. */
export async function albumTracks(albumId: string) {
  const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId } } }))
  rememberAlbums([a])
  return albumOrder(a.tracks)
}

/** Everything an artist released, newest first (iOS R33): at most 30 releases. */
export async function artistTracks(artistId: string, releases?: SimpleAlbum[]) {
  const list = releases ?? (await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId } } }))).releases
  const all = await Promise.all(newestFirst(list).slice(0, 30).map((a) => albumTracks(a.id).catch(() => [] as Track[])))
  return all.flat()
}
