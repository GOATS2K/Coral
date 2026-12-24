import type { PlaylistSummary, SimpleAlbum, Track } from '../api/client'
import type { PlaybackContext } from '../state/atoms'

/**
 * Where the player bar's title goes: the place playback started, named for the "Playing from …" tooltip.
 * A place with no page or that's gone (a deleted playlist, recommendations, none) falls back to the album, unnamed.
 */
export function playingFrom(track: Track, context: PlaybackContext | null, albums: Map<string, SimpleAlbum>, playlists: PlaylistSummary[]):
  { to: string; name: string | null } {
  const album = { to: `/albums/${track.album.id}`, name: null }
  if (!context) return album
  const { kind, id } = context
  switch (kind) {
    case 'album': {
      const name = id === track.album.id ? track.album.name : albums.get(id)?.name
      return name ? { to: `/albums/${id}`, name } : album
    }
    case 'playlist': {
      const p = playlists.find((x) => x.id === id)
      return p ? { to: `/playlists/${id}`, name: p.name } : album
    }
    case 'artist': {
      const a = track.artists.find((x) => x.id === id)
      return a ? { to: `/artists/${id}`, name: a.name } : album
    }
    // The Discography page is part of the artist page now; other apps may still send this kind.
    case 'discography': return id ? { to: `/artists/${id}`, name: track.artists.find((x) => x.id === id)?.name ?? context.name ?? null } : album
    case 'favourites': return { to: '/favourites', name: 'Favourites' }
    case 'tracks': return { to: '/tracks', name: 'Tracks' }
    case 'search': return id ? { to: `/search?q=${encodeURIComponent(id)}`, name: 'Search' } : album
    // A radio has no page: the title opens the album, and the tooltip names the radio
    case 'radio': return context.name ? { to: album.to, name: `${context.name} radio` } : album
    default: return album
  }
}
