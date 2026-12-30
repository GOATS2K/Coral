import { Link } from 'react-router'
import type { SimpleAlbum, Track } from '../api/client'
import { artistLine, kindLabel, plural } from '../lib/format'
import * as engine from '../player/engine'
import type { PlaybackContext, View } from '../state/atoms'
import { artistMenu } from '../lib/menus'
import { menuProps } from '../state/menu'
import { openMenuAt, type MenuSpec } from '../state/menu'
import { ArtistYear } from './Cards'
import { Cover } from './Cover'
import * as I from './icons'

export type SortOption = { value: string; label: string }

/** The top-bar sort button: opens the menu (220px) with a checkmark column, as for every sort. */
/** `named`: a chip with the sort's name, beside a list's filters. */
export function SortMenu({ options, value, onChange, named }: { options: SortOption[]; value: string; onChange: (v: string) => void; named?: boolean }) {
  const spec = (): MenuSpec => ({
    label: 'Sort by', width: 220,
    groups: [options.map((o) => ({
      label: o.label, checked: o.value === value,
      icon: o.value === value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => onChange(o.value),
    }))],
  })
  if (named) return (
    <button className="chip mix-open" aria-haspopup="menu" onClick={(e) => openMenuAt(spec(), e.currentTarget, null, e.detail === 0)}>
      <I.Sort size={16} />Sort by: {options.find((o) => o.value === value)?.label}<I.ChevronDown size={14} />
    </button>
  )
  return <button className="ib plain" aria-label="Sort" aria-haspopup="menu" onClick={(e) => openMenuAt(spec(), e.currentTarget, null, e.detail === 0)}><I.Sort size={20} /></button>
}

/** Grid / list switch: a small segmented pair in the top bar. */
export function ViewSwitch({ value, onChange }: { value: View; onChange: (v: View) => void }) {
  return (
    <div className="view-switch" role="group" aria-label="View">
      <button className="ib" aria-label="Grid" aria-pressed={value === 'grid'} onClick={() => onChange('grid')}><I.Grid /></button>
      <button className="ib" aria-label="List" aria-pressed={value === 'list'} onClick={() => onChange('list')}><I.List /></button>
    </div>
  )
}

/** Artists-page cell: 48px person tile, name 17/400, "N albums". */
/** "N releases" from the server's releaseCount: every album the artist is linked to, any role or type. */
export function ArtistCell({ id, name, releases, favorited = false }: { id: string; name: string; releases?: number; favorited?: boolean }) {
  const line = releases ? plural(releases, 'release') : null
  return (
    <Link to={`/artists/${id}`} className="artist-cell" {...menuProps(() => artistMenu({ id, name, favorited }))}>
      <div className="person" aria-hidden="true"><I.Person size={20} /></div>
      <span>
        <b className="ell">{name}</b>
        {line && <i className="ell">{line}</i>}
      </span>
    </Link>
  )
}

/** List-view album row: 64px, 48px art, title, then "Artist · 2023" or "Album · 2019". */
export function AlbumRow({ album, subtitle = 'artist' }: { album: SimpleAlbum; subtitle?: 'artist' | 'type' | 'compilation' }) {
  const sub = subtitle !== 'artist'
    ? [subtitle === 'type' ? kindLabel(album.type) : 'Compilation', album.releaseYear || null].filter(Boolean).join(' · ')
    : <ArtistYear artist={artistLine(album.artists, album.type)} year={album.releaseYear} />
  return (
    <Link to={`/albums/${album.id}`} className="album-row">
      <Cover artwork={album.artworks} alt={`Cover of ${album.name}`} size="small" className="" />
      <span>
        <b className="ell">{album.name}</b>
        <i className={typeof sub === 'string' ? 'ell' : 'split'}>{sub}</i>
      </span>
    </Link>
  )
}

/** Play and Shuffle pills for a list of tracks. */
/** `onPlay` and `onShuffle` replace putting `tracks` in the queue (the Tracks page asks the server). */
export function PlayShuffle({ tracks, context, onPlay, onShuffle, off }: {
  tracks: Track[]; context: PlaybackContext; onPlay?: () => void; onShuffle?: () => void
  /** Shown, and off: only greyed rows. */
  off?: boolean
}) {
  if (!tracks.length && !off) return null
  return (
    <div className="play-shuffle">
      <button className="pill accent" disabled={off} onClick={onPlay ?? (() => engine.playTracks(tracks, 0, context, false))}><I.Play />Play</button>
      <button className="pill" disabled={off} onClick={onShuffle ?? (() => engine.playTracks(tracks, 0, context, true))}><I.Shuffle />Shuffle</button>
    </div>
  )
}
