import { api, get, type SimpleAlbum, type Track } from '../api/client'
import { rememberAlbums } from './albums'

/**
 * Album order (user ruling 2026-12-04): the server's sortIndex when it sends one (b3c97a9 and later). Older servers:
 * disc (0 counts as 1), then track number, and an untagged track (0) falls back to its index in the album.
 */
export function albumOrder<T extends Pick<Track, 'discNumber' | 'trackNumber'> & { sortIndex?: number }>(tracks: T[]): T[] {
  if (tracks.every((t) => typeof t.sortIndex === 'number')) return [...tracks].sort((x, y) => x.sortIndex! - y.sortIndex!)
  return tracks
    .map((t, i) => ({ t, i, d: t.discNumber || 1, n: t.trackNumber || i + 1 }))
    .sort((x, y) => x.d - y.d || x.n - y.n || x.i - y.i)
    .map((x) => x.t)
}
/** Album-ordered tracks in runs of one disc (0 counts as 1), for the W18 disc headers. */
export function byDisc<T extends Pick<Track, 'discNumber'>>(tracks: T[]) {
  const discs: { disc: number; tracks: T[] }[] = []
  for (const t of tracks) {
    const disc = t.discNumber || 1
    const last = discs[discs.length - 1]
    if (last?.disc === disc) last.tracks.push(t)
    else discs.push({ disc, tracks: [t] })
  }
  return discs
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
