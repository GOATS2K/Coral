import { useAtom, useAtomValue } from 'jotai'
import type { DragEvent, HTMLAttributes, ReactNode, SyntheticEvent } from 'react'
import { NavLink } from 'react-router'
import type { PlaylistSummary } from '../api/client'
import { usePlaylists } from '../api/queries'
import { trackArtwork } from '../lib/albums'
import { plural } from '../lib/format'
import { addTracksToPlaylist } from '../lib/menus'
import { moveInPlaylist } from '../lib/playlistOrder'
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
 * elsewhere on it. One of its own rows moves to another place in the list, also with Alt+Up and Alt+Down.
 * `rows`: the entries its list shows, in order.
 */
export function usePlaylistDrop(p: { id: string; name: string }, rows: string[] = []): HTMLAttributes<HTMLDivElement> {
  const [drag, setDrag] = useAtom(trackDragAtom)
  const offline = useAtomValue(offlineAtom)
  const own = drag?.from === p.id
  const takes = !!drag && !offline && (!own || drag.tracks.length === 1)
  return {
    // After the row's own start
    onDragStart: (e) => {
      const entry = rows[rowOf(e)]
      if (entry) setDrag((d) => d && { ...d, from: p.id, entry })
    },
    onKeyDown: (e) => {
      const step = e.key === 'ArrowUp' ? -1 : e.key === 'ArrowDown' ? 1 : 0
      const entry = rows[rowOf(e)]
      if (!e.altKey || !step || !entry) return
      e.preventDefault()
      moveInPlaylist(p.id, entry, (from) => from + step)
    },
    onDragOver: (e) => {
      if (!drag || !takes) return
      e.preventDefault()
      e.dataTransfer.dropEffect = own ? 'move' : 'copy'
      const pane = e.currentTarget.closest('.content')
      if (pane) scrollNearEdge(e, pane)
      const place = placeIn(e, own)
      if (drag.place !== place) setDrag({ ...drag, place })
    },
    onDragLeave: (e) => {
      if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setDrag((d) => d?.place === undefined ? d : { ...d, place: undefined })
    },
    onDrop: (e) => {
      if (!drag || !takes) return
      e.preventDefault()
      const place = placeIn(e, own)
      if (!own) void addTracksToPlaylist(p.id, p.name, drag.tracks, undefined, place)
      else if (place !== undefined && drag.entry) moveInPlaylist(p.id, drag.entry, (from) => place > from ? place - 1 : place)
    },
  }
}

/** Where the dragged tracks go in the open playlist's list of `count` rows, which are all as high. */
export function DropLine({ count }: { count: number }) {
  const place = useAtomValue(trackDragAtom)?.place
  return place === undefined ? null : <div className="drop-line" style={{ top: `${place / count * 100}%` }} aria-hidden="true" />
}

const ownRows = (page: Element) => Array.from(page.querySelectorAll<HTMLElement>('.own-rows .tr'))
/** The place of the event's row in the playlist; -1 outside its list. */
const rowOf = (e: SyntheticEvent) => ownRows(e.currentTarget).indexOf((e.target as Element).closest<HTMLElement>('.tr')!)

/** The gap nearest the pointer: the rows are the playlist's, in its order. Away from the list, the end; for its `own` row none. */
function placeIn(e: DragEvent, own: boolean) {
  const rows = ownRows(e.currentTarget).map((r) => r.getBoundingClientRect())
  if (own && (e.clientY < rows[0].top || e.clientY > rows[rows.length - 1].bottom)) return undefined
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
