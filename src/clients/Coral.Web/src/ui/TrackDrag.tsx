import { useAtom, useAtomValue } from 'jotai'
import type { ReactNode } from 'react'
import { NavLink } from 'react-router'
import type { PlaylistSummary } from '../api/client'
import { usePlaylists } from '../api/queries'
import { trackArtwork } from '../lib/albums'
import { plural } from '../lib/format'
import { addTracksToPlaylist } from '../lib/menus'
import { albumsAtom } from '../state/atoms'
import { offlineAtom } from '../state/net'
import { showToast } from '../state/toast'
import { scrollNearEdge, trackDragAtom } from '../state/trackDrag'
import { Cover, Mosaic } from './Cover'

/** What is in the hand: the cover and the title, or "4 tracks". The browser draws it at the pointer (setDragImage). */
export function DragChip() {
  const tracks = useAtomValue(trackDragAtom)?.tracks
  const albums = useAtomValue(albumsAtom)
  if (!tracks?.length) return null
  return (
    <div className="drag-image" aria-hidden="true">
      <div className="drag-chip">
        <Cover artwork={trackArtwork(tracks[0], albums)} alt="" size="small" className="" />
        <span className="ell">{tracks.length > 1 ? plural(tracks.length, 'track') : tracks[0].title}</span>
      </div>
    </div>
  )
}

/**
 * A pinned row in the sidebar or the rail's list. A playlist takes the dragged tracks. Favourites and Recently played
 * don't, and say so when the tracks are let go there. Offline none does, which shows as soon as the tracks are over one.
 */
export function PinnedRow({ to, playlist, children }: { to: string; playlist?: PlaylistSummary; children: ReactNode }) {
  const [drag, setDrag] = useAtom(trackDragAtom)
  const offline = useAtomValue(offlineAtom)
  const look = !drag ? '' : offline || !playlist ? ' no-drop' : drag.over === to ? ' drop' : ''
  return (
    <NavLink to={to} className={`pl${look}`}
      onDragOver={(e) => {
        if (!drag) return
        if (drag.over !== to) {
          setDrag({ ...drag, over: to })
          if (offline) showToast({ text: 'Can’t reach the server.' })
        }
        if (offline) return
        e.preventDefault()
        e.dataTransfer.dropEffect = playlist ? 'copy' : 'move'
      }}
      onDragLeave={(e) => {
        if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag((d) => d?.over === to ? { ...d, over: undefined } : d)
      }}
      onDrop={(e) => {
        if (!drag || offline) return
        e.preventDefault()
        if (playlist) void addTracksToPlaylist(playlist.id, playlist.name, drag.tracks)
        else showToast({ text: 'Tracks can only go to playlists.' })
      }}>
      {children}
    </NavLink>
  )
}

export function PlaylistRow({ p }: { p: PlaylistSummary }) {
  return <PinnedRow to={`/playlists/${p.id}`} playlist={p}><Mosaic artworks={p.artworks} small /><span className="ell">{p.name}</span></PinnedRow>
}

/** The rail has no playlists: they open beside it when tracks are dragged over its Playlists item. */
export function RailPlaylists() {
  const drag = useAtomValue(trackDragAtom)
  const playlists = usePlaylists()
  if (!drag?.list || !playlists.length) return null
  return <div className="rail-list" onDragOver={scrollNearEdge}>{playlists.map((p) => <PlaylistRow key={p.id} p={p} />)}</div>
}
