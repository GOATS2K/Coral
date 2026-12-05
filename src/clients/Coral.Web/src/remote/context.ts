import type { PlaybackContext } from '../state/atoms'
import type { ContextKind, PlaybackContextDto } from './types'

/** "Playing from …" between the app's contexts and the hub's. */
const toHub: Record<PlaybackContext['kind'], ContextKind> = {
  album: 'Album', playlist: 'Playlist', artist: 'Artist', search: 'Search', tracks: 'Tracks', favourites: 'Favorites', discography: 'Discography',
}
const fromHub = Object.fromEntries(Object.entries(toHub).map(([k, v]) => [v, k])) as Partial<Record<ContextKind, PlaybackContext['kind']>>

export function contextDto(c: PlaybackContext | null): PlaybackContextDto | null {
  return c ? { kind: toHub[c.kind], id: c.id || null } : null
}

export function fromContextDto(c: PlaybackContextDto | null | undefined): PlaybackContext | null {
  const kind = c ? fromHub[c.kind] : undefined
  return kind ? { kind, id: c?.id ?? '' } : null
}
