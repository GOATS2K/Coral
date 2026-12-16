import type { PlaybackContext } from '../state/atoms'
import type { PlaybackContextDto } from './types'

/**
 * "Playing from …" between the app's contexts and the hub's, as Coral.Desktop sends them (Player.Hub, FromHub).
 * The hub's id is a GUID: a search goes as its text in name, Favourites and Tracks go with no id.
 * The hub has no Radio kind (Desktop and iOS reject unknown kinds), so a radio goes as Other with the seed's id,
 * and Other comes back as no context.
 */
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i
const idOrNull = (id: string | null | undefined) => id && guid.test(id) ? id : null

export function contextDto(c: PlaybackContext | null): PlaybackContextDto | null {
  if (!c) return null
  switch (c.kind) {
    case 'album': return { kind: 'Album', id: idOrNull(c.id) }
    case 'playlist': return { kind: 'Playlist', id: idOrNull(c.id) }
    case 'artist': return { kind: 'Artist', id: idOrNull(c.id) }
    case 'discography': return { kind: 'Discography', id: idOrNull(c.id) }
    case 'search': return { kind: 'Search', id: null, name: c.id || null }
    case 'favourites': return { kind: 'Favorites', id: null }
    case 'tracks': return { kind: 'Tracks', id: null }
    case 'radio': return { kind: 'Other', id: idOrNull(c.id) }
  }
}

const withId = (kind: 'album' | 'playlist' | 'artist' | 'discography', id: string | null | undefined): PlaybackContext | null =>
  id ? { kind, id } : null

export function fromContextDto(c: PlaybackContextDto | null | undefined): PlaybackContext | null {
  if (!c) return null
  switch (c.kind) {
    case 'Album': return withId('album', c.id)
    case 'Playlist': return withId('playlist', c.id)
    case 'Artist': return withId('artist', c.id)
    case 'Discography': return withId('discography', c.id)
    case 'Search': return c.name ? { kind: 'search', id: c.name } : null
    // The pages compare these ids with the playing context
    case 'Favorites': return { kind: 'favourites', id: 'favourites' }
    case 'Tracks': return { kind: 'tracks', id: 'tracks' }
    default: return null
  }
}
