import { useAtom, useAtomValue } from 'jotai'
import type { DragEvent, HTMLAttributes, ReactNode } from 'react'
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

/**
 * The open playlist's page takes dragged tracks: between two rows of its list, and at the end when they are let go
 * elsewhere on it. Its own rows it doesn't take again.
 */
export function usePlaylistDrop(p: { id: string; name: string }): HTMLAttributes<HTMLDivElement> {
  const [drag, setDrag] = useAtom(trackDragAtom)
  const offline = useAtomValue(offlineAtom)
  const takes = !!drag && !offline && drag.from !== p.id
  return {
    // After the row's own start
    onDragStart: (e) => { if ((e.target as Element).closest('.own-rows')) setDrag((d) => d && { ...d, from: p.id }) },
    onDragOver: (e) => {
      if (!drag || !takes) return
      e.preventDefault()
      e.dataTransfer.dropEffect = 'copy'
      const pane = e.currentTarget.closest('.content')
      if (pane) scrollNearEdge(e, pane)
      const place = placeIn(e)
      if (drag.place !== place) setDrag({ ...drag, place })
    },
    onDragLeave: (e) => {
      if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag((d) => d?.place === undefined ? d : { ...d, place: undefined })
    },
    onDrop: (e) => {
      if (!drag || !takes) return
      e.preventDefault()
      void addTracksToPlaylist(p.id, p.name, drag.tracks, undefined, placeIn(e))
    },
  }
}

/** Where the dragged tracks go in the open playlist's list of `count` rows, which are all as high. */
export function DropLine({ count }: { count: number }) {
  const place = useAtomValue(trackDragAtom)?.place
  return place === undefined ? null : <div className="drop-line" style={{ top: `${place / count * 100}%` }} aria-hidden="true" />
}

/** The gap nearest the pointer: the rows are the playlist's, in its order. Away from the list, the end. */
function placeIn(e: DragEvent) {
  const rows = Array.from(e.currentTarget.querySelectorAll<HTMLElement>('.own-rows .tr')).map((r) => r.getBoundingClientRect())
  if (!rows.length || e.clientY < rows[0].top - 26) return rows.length
  const at = rows.findIndex((r) => e.clientY < r.top + r.height / 2)
  return at < 0 ? rows.length : at
}

/** The rail has no playlists: they open beside it when tracks are dragged over its Playlists item. */
export function RailPlaylists() {
  const drag = useAtomValue(trackDragAtom)
  const playlists = usePlaylists()
  if (!drag?.list || !playlists.length) return null
  return <div className="rail-list" onDragOver={(e) => scrollNearEdge(e)}>{playlists.map((p) => <PlaylistRow key={p.id} p={p} />)}</div>
}
