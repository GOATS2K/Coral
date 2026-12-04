import { useEffect, useRef, useState } from 'react'
import { Link } from 'react-router'
import type { SimpleAlbum, Track } from '../api/client'
import { albumType, artistLine, plural } from '../lib/format'
import * as engine from '../player/engine'
import type { PlaybackContext, View } from '../state/atoms'
import { artistMenu } from '../lib/menus'
import { menuProps } from '../state/menu'
import { Cover } from './Cover'
import * as I from './icons'

export type SortOption = { value: string; label: string }

/** The top-bar sort button and its menu (the iOS R32 sort menu: a checkmark on the current order). */
export function SortMenu({ options, value, onChange }: { options: SortOption[]; value: string; onChange: (v: string) => void }) {
  const [open, setOpen] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const away = (e: PointerEvent) => { if (!ref.current?.contains(e.target as Node)) setOpen(false) }
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') { e.stopPropagation(); setOpen(false) } }
    window.addEventListener('pointerdown', away)
    window.addEventListener('keydown', esc, true)
    return () => { window.removeEventListener('pointerdown', away); window.removeEventListener('keydown', esc, true) }
  }, [open])
  return (
    <div className="menu-anchor" ref={ref}>
      <button className="ib plain" aria-label="Sort" aria-haspopup="menu" aria-expanded={open} onClick={() => setOpen(!open)}><I.Sort size={20} /></button>
      {open && (
        <div className="menu" role="menu" aria-label="Sort by">
          {options.map((o) => (
            <button key={o.value} role="menuitemradio" aria-checked={o.value === value} onClick={() => { onChange(o.value); setOpen(false) }}>
              <span className="check">{o.value === value && <I.Check />}</span>{o.label}
            </button>
          ))}
        </div>
      )}
    </div>
  )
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
export function ArtistCell({ id, name, albums, favorited = false }: { id: string; name: string; albums?: number; favorited?: boolean }) {
  return (
    <Link to={`/artists/${id}`} className="artist-cell" {...menuProps(() => artistMenu({ id, name, favorited }))}>
      <div className="person" aria-hidden="true"><I.Person size={20} /></div>
      <span>
        <b className="ell">{name}</b>
        {!!albums && <i className="ell">{plural(albums, 'album')}</i>}
      </span>
    </Link>
  )
}

/** List-view album row (iOS R32AlbumsList): 64px, 48px art, title, then "Artist · 2023" or "Album · 2019". */
export function AlbumRow({ album, subtitle = 'artist' }: { album: SimpleAlbum; subtitle?: 'artist' | 'type' }) {
  const sub = [subtitle === 'type' ? albumType(album.type) : artistLine(album.artists, album.type), album.releaseYear || null].filter(Boolean).join(' · ')
  return (
    <Link to={`/albums/${album.id}`} className="album-row">
      <Cover artwork={album.artworks} alt={`Cover of ${album.name}`} size="small" className="" />
      <span>
        <b className="ell">{album.name}</b>
        <i className="ell">{sub}</i>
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
