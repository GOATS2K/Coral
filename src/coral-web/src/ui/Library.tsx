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

/** The top-bar sort button: opens the W4 menu (220px) with a checkmark column (Round W5 ruling for every sort). */
export function SortMenu({ options, value, onChange }: { options: SortOption[]; value: string; onChange: (v: string) => void }) {
  const spec = (): MenuSpec => ({
    label: 'Sort by', width: 220,
    groups: [options.map((o) => ({
      label: o.label, checked: o.value === value,
      icon: o.value === value ? <I.Check /> : <span style={{ width: 18 }} />, onSelect: () => onChange(o.value),
    }))],
  })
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
export type ReleaseCount = { own: number; all: number }

/** "N releases" for the artist's own releases, else "Appears on N releases" (README c4638c3); nothing with none. */
function releaseText(c: ReleaseCount | undefined) {
  if (!c?.all) return null
  return c.own > 0 ? plural(c.own, 'release') : `Appears on ${plural(c.all, 'release')}`
}

export function ArtistCell({ id, name, releases, favorited = false }: { id: string; name: string; releases?: ReleaseCount; favorited?: boolean }) {
  const line = releaseText(releases)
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

/** List-view album row (iOS R32AlbumsList): 64px, 48px art, title, then "Artist · 2023" or "Album · 2019". */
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
export function PlayShuffle({ tracks, context }: { tracks: Track[]; context: PlaybackContext }) {
  if (!tracks.length) return null
  return (
    <div className="play-shuffle">
      <button className="pill accent" onClick={() => engine.playTracks(tracks, 0, context, false)}><I.Play />Play</button>
      <button className="pill" onClick={() => engine.playTracks(tracks, 0, context, true)}><I.Shuffle />Shuffle</button>
    </div>
  )
}
