import { api, get, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from './albums'

const inOrder = (tracks: Track[]) => [...tracks].sort((x, y) => x.discNumber - y.discNumber || x.trackNumber - y.trackNumber)
export const newestFirst = (a: SimpleAlbum[]) => [...a].sort((x, y) => (y.releaseYear || 0) - (x.releaseYear || 0) || y.createdAt.localeCompare(x.createdAt))

/** An album's tracks in disc and track order. */
export async function albumTracks(albumId: string) {
  const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId } } }))
  rememberAlbums([a])
  return inOrder(a.tracks)
}

/** Everything an artist released, newest first (iOS R33): at most 30 releases. */
export async function artistTracks(artistId: string, releases?: SimpleAlbum[]) {
  const list = releases ?? (await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId } } }))).releases
  const all = await Promise.all(newestFirst(list).slice(0, 30).map((a) => albumTracks(a.id).catch(() => [] as Track[])))
  return all.flat()
}
