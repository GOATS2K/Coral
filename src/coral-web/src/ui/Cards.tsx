import { useLayoutEffect, useRef } from 'react'
import { Link } from 'react-router'
import type { PlaylistSummary, SimpleAlbum } from '../api/client'
import { fitYear } from '../lib/fitYears'
import { artistLine, kindLabel, plural } from '../lib/format'
import { albumMenu, playlistMenu } from '../lib/menus'
import { menuProps } from '../state/menu'
import { Cover, Mosaic } from './Cover'

/** "Artist · Year": the artist truncates and the year stays whole (user ruling 2026-12-04), right after the ellipsis; no year, the artist only. */
export function ArtistYear({ artist, year }: { artist: string; year?: number | null }) {
  const ref = useRef<HTMLSpanElement>(null)
  useLayoutEffect(() => { if (year) fitYear(ref.current) }, [artist, year])
  return (
    <>
      <span className="ell" ref={ref}>{artist}</span>
      {!!year && <span className="yr">{artist ? ' · ' : ''}{year}</span>}
    </>
  )
}

export function AlbumCard({ album, subtitle = 'artist', subtitleText }: { album: SimpleAlbum; subtitle?: 'artist' | 'type' | 'compilation'; subtitleText?: string }) {
  const sub = subtitleText ?? (subtitle !== 'artist'
    ? [subtitle === 'type' ? kindLabel(album.type) : 'Compilation', album.releaseYear || null].filter(Boolean).join(' · ')
    : <ArtistYear artist={artistLine(album.artists, album.type)} year={album.releaseYear} />)
  return (
    <Link to={`/albums/${album.id}`} className="card" {...menuProps(() => albumMenu(album))}>
      <Cover artwork={album.artworks} alt={`Cover of ${album.name}`} />
      <b className="ell">{album.name}</b>
      <i className={typeof sub === 'string' ? 'ell sub' : 'sub split'}>{sub}</i>
    </Link>
  )
}

export function PlaylistCard({ playlist, subtitle }: { playlist: PlaylistSummary; subtitle?: string }) {
  return (
    <Link to={`/playlists/${playlist.id}`} className="card" {...menuProps(() => playlistMenu(playlist))}>
      <Mosaic artworks={playlist.artworks} />
      <b className="ell">{playlist.name}</b>
      <i className="ell sub">{subtitle ?? plural(playlist.trackCount, 'track')}</i>
    </Link>
  )
}

export function Section({ title, more, children }: { title: string; more?: { to: string; label?: string }; children: React.ReactNode }) {
  return (
    <section className="section">
      <div className="h2">
        <h2>{title}</h2>
        {more && <Link to={more.to}>{more.label ?? 'See all'}</Link>}
      </div>
      {children}
    </section>
  )
}
