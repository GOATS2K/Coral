import type { SharedAlbum } from '../state/share'
import type { Album } from '../api/client'

/**
 * A shared album's page (/share/<token>): the token, else null. Such a page never becomes the app or the other way
 * round without loading again. In it the player plays through the link: no play is logged and no recommendations load,
 * also when this browser is signed in.
 */
export const sharedToken = typeof location === 'undefined' ? null : /^\/share\/([^/]+)/.exec(location.pathname)?.[1] ?? null

/** The shared album as the pages and the player know an album. Its ids are the link's own. */
export function albumOf(token: string, a: SharedAlbum): Album {
  const artist = (name: string) => ({ id: name, name, favorited: false })
  return {
    id: token, name: a.name, type: a.type, releaseYear: a.releaseYear, releaseDate: a.releaseDate, artworks: a.artworks,
    artists: a.artists.map(artist), genres: [], createdAt: '', favorited: false,
    trackCount: a.tracks.length, discCount: new Set(a.tracks.map((t) => Math.max(1, t.discNumber))).size,
    tracks: a.tracks.map((t, i) => ({
      id: t.key, title: t.title, durationInSeconds: t.durationInSeconds, trackNumber: t.trackNumber, discNumber: t.discNumber, sortIndex: i,
      album: { id: token, name: a.name }, artists: t.artists.map((x) => ({ ...artist(x.name), role: x.role })),
      genre: t.genre ? { id: t.genre, name: t.genre } : undefined, genres: [], favorited: false, format: t.format,
    })),
  }
}
