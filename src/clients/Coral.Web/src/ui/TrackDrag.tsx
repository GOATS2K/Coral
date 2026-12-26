import { useAtomValue } from 'jotai'
import { NavLink } from 'react-router'
import type { PlaylistSummary } from '../api/client'
import { usePlaylists } from '../api/queries'
import { trackArtwork } from '../lib/albums'
import { plural } from '../lib/format'
import { albumsAtom } from '../state/atoms'
import { offlineAtom } from '../state/net'
import { trackDragAtom } from '../state/trackDrag'
import { Cover, Mosaic } from './Cover'

/** What is in the hand: the cover and the title, or "4 tracks". The browser draws it at the pointer (setDragImage). */
export function DragChip() {
  const tracks = useAtomValue(trackDragAtom)?.tracks
  const albums = useAtomValue(albumsAtom)
  if (!tracks?.length) return null
  return (
    <div className="drag-chip" aria-hidden="true">
      <Cover artwork={trackArtwork(tracks[0], albums)} alt="" size="small" className="" />
      <span className="ell">{tracks.length > 1 ? plural(tracks.length, 'track') : tracks[0].title}</span>
    </div>
  )
}

/** A playlist in the sidebar and in the rail's list: tracks are dropped on it. */
export function PlaylistRow({ p }: { p: PlaylistSummary }) {
  const drag = useAtomValue(trackDragAtom)
  const offline = useAtomValue(offlineAtom)
  return (
    <NavLink to={`/playlists/${p.id}`} className={`pl${drag && offline ? ' no-drop' : drag?.over === p.id ? ' drop' : ''}`}>
      <Mosaic artworks={p.artworks} small /><span className="ell">{p.name}</span>
    </NavLink>
  )
}

/** The rail has no playlists: they open beside it when tracks are dragged over its Playlists item. */
export function RailPlaylists() {
  const drag = useAtomValue(trackDragAtom)
  const playlists = usePlaylists()
  if (!drag?.list || !playlists.length) return null
  return <div className="rail-list">{playlists.map((p) => <PlaylistRow key={p.id} p={p} />)}</div>
}
