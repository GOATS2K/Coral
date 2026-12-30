import { useAtomValue } from 'jotai'
import { Children, useCallback, useLayoutEffect, useRef, useState, type CSSProperties, type ReactNode } from 'react'
import { Link } from 'react-router'
import { api, art, get, type PlaylistSummary, type SimpleAlbum, type Track } from '../api/client'
import { dominantColor, type Dominant } from '../lib/color'
import { fitYear } from '../lib/fitYears'
import { artistLine, kindLabel, plural } from '../lib/format'
import { albumMenu, playlistMenu } from '../lib/menus'
import { albumTracks } from '../lib/tracks'
import * as engine from '../player/engine'
import { contextAtom, pausedAtom } from '../state/atoms'
import { menuProps, openMenuAt, type MenuSpec } from '../state/menu'
import { Cover, Mosaic } from './Cover'
import * as I from './icons'

/** "Artist · Year": the artist truncates and the year stays whole, right after the ellipsis; no year, the artist only. */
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

export function AlbumCard({ album, subtitle = 'artist', subtitleText, style }: { album: SimpleAlbum; style?: CSSProperties; subtitle?: 'artist' | 'type' | 'compilation'; subtitleText?: string }) {
  const sub = subtitleText ?? (subtitle !== 'artist'
    ? [subtitle === 'type' ? kindLabel(album.type) : 'Compilation', album.releaseYear || null].filter(Boolean).join(' · ')
    : <ArtistYear artist={artistLine(album.artists, album.type)} year={album.releaseYear} />)
  const small = art(album.artworks, 'small')
  return (
    <HoverCard to={`/albums/${album.id}`} menu={() => albumMenu(album)} urls={small ? [small] : []} kind="album" id={album.id} label={album.name}
      load={() => albumTracks(album.id)} style={style}>
      <Cover artwork={album.artworks} alt={`Cover of ${album.name}`} />
      <b className="ell">{album.name}</b>
      <i className={typeof sub === 'string' ? 'ell sub' : 'sub split'}>{sub}</i>
    </HoverCard>
  )
}

export function PlaylistCard({ playlist, subtitle }: { playlist: PlaylistSummary; subtitle?: string }) {
  const urls = playlist.artworks.map((a) => art(a, 'small')).filter((u): u is string => !!u)
  const load = async () => (await get(api.GET('/api/playlists/{playlistId}', { params: { path: { playlistId: playlist.id } } })))
    .tracks.sort((x, y) => x.position - y.position).map((x) => x.track)
  return (
    <HoverCard to={`/playlists/${playlist.id}`} menu={() => playlistMenu(playlist)} urls={urls} kind="playlist" id={playlist.id} label={playlist.name}
      load={load} canPlay={playlist.trackCount > 0}>
      <Mosaic artworks={playlist.artworks} />
      <b className="ell">{playlist.name}</b>
      <i className="ell sub">{subtitle ?? plural(playlist.trackCount, 'track')}</i>
    </HoverCard>
  )
}

/** The play triangle, its bounding box centred in the circle (nudged left in its 24 box). */
const PlayGlyph = () => (
  <svg viewBox="0 0 24 24" width="22" height="22" fill="currentColor" aria-hidden="true">
    <path transform="translate(-0.9 0)" d="M8 5.6a1 1 0 0 1 1.5-.9l10 6.4a1 1 0 0 1 0 1.8l-10 6.4A1 1 0 0 1 8 18.4z" />
  </svg>
)

/**
 * On mouse layouts, hovering or focusing a card dims its art and shows play (in the cover's dominant
 * colour) and ··· (the card's menu). The buttons sit beside the link, not inside it. The colour is read on first hover.
 */
export function HoverCard({ to, menu, urls, kind, id, label, load, canPlay = true, style, children }: {
  to: string; menu: () => MenuSpec; urls: string[]; kind: 'album' | 'playlist'; id: string; label: string
  load: () => Promise<Track[]>; canPlay?: boolean; style?: CSSProperties; children: ReactNode
}) {
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const here = context?.kind === kind && context.id === id
  const [dom, setDom] = useState<Dominant | null>(null)
  const card = useRef<HTMLAnchorElement>(null)
  const warm = () => { if (!dom) void dominantColor(urls).then(setDom) }
  if (here && !dom) warm()
  const play = async () => here ? engine.toggle() : engine.playTracks(await load(), 0, { kind, id }, false)
  return (
    <div className={`card-wrap${here ? ' here' : ''}`} style={style} onPointerEnter={warm} onFocus={warm}>
      <Link ref={card} to={to} className="card" {...menuProps(menu)}>{children}</Link>
      <div className="card-hover">
        <span className="card-dim" />
        {canPlay && (
          <button className="card-play" style={dom ? { background: dom.fill, color: dom.ink } : undefined}
            aria-label={here && !paused ? `Pause ${label}` : `Play ${label}`} onClick={() => void play()}>
            {here && !paused ? <I.Pause size={22} /> : <PlayGlyph />}
          </button>
        )}
        <button className="card-more" aria-label={`More options for ${label}`} aria-haspopup="menu"
          onClick={(e) => openMenuAt(menu(), e.currentTarget, card.current, e.detail === 0)}><I.More size={20} /></button>
      </div>
    </div>
  )
}

export function Section({ title, more, actions, children }: { title: string; more?: { to: string; label?: string } | { onClick: () => void }; actions?: ReactNode; children: ReactNode }) {
  return (
    <section className="section">
      <div className="h2">
        <h2>{title}</h2>
        {(more || actions) && (
          <div className="h2-actions">
            {more && ('to' in more ? <Link to={more.to}>{more.label ?? 'See all'}</Link> : <button className="link" onClick={more.onClick}>See all</button>)}
            {actions}
          </div>
        )}
      </div>
      {children}
    </section>
  )
}

/** A single horizontally scrollable row of cards with left/right arrows when cards overflow. */
export function ScrollSection({ title, more, children }: { title: string; more?: { to: string; label?: string } | { onClick: () => void }; children: ReactNode }) {
  const row = useRef<HTMLDivElement>(null)
  const [cols, setCols] = useState(4)
  const [nav, setNav] = useState({ left: false, right: false })

  const sync = useCallback(() => {
    const el = row.current
    if (!el) return
    const left = el.scrollLeft > 1
    const right = el.scrollLeft + el.clientWidth < el.scrollWidth - 1
    setNav((p) => (p.left === left && p.right === right ? p : { left, right }))
  }, [])

  const count = Children.count(children)

  useLayoutEffect(() => {
    const el = row.current
    if (!el) return
    const measure = () => {
      const style = getComputedStyle(el)
      const w = el.clientWidth - parseFloat(style.paddingLeft) - parseFloat(style.paddingRight)
      const next = Math.max(1, Math.floor((w + 24) / (150 + 24)))
      setCols((c) => (c === next ? c : next))
      sync()
    }
    measure()
    const ro = new ResizeObserver(measure)
    ro.observe(el)
    return () => ro.disconnect()
  }, [sync])

  useLayoutEffect(sync, [cols, count, sync])

  const step = (dir: -1 | 1) => {
    const el = row.current
    if (!el) return
    const style = getComputedStyle(el)
    const gap = parseFloat(style.columnGap) || parseFloat(style.gap) || 0
    const pad = parseFloat(style.paddingLeft) + parseFloat(style.paddingRight)
    const behavior = window.matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth'
    el.scrollBy({ left: dir * (el.clientWidth - pad + gap), behavior })
  }

  const arrows = (nav.left || nav.right) ? (
    <div className="scroll-arrows">
      <button type="button" className="ib glass sm" aria-label={`Scroll ${title} left`} disabled={!nav.left} onClick={() => step(-1)}>
        <I.Back size={16} />
      </button>
      <button type="button" className="ib glass sm" aria-label={`Scroll ${title} right`} disabled={!nav.right} onClick={() => step(1)}>
        <I.Forward size={16} />
      </button>
    </div>
  ) : null

  return (
    <Section title={title} more={more} actions={arrows}>
      <div className="cards scroll-row" ref={row} onScroll={sync} style={{ '--cols': cols } as CSSProperties}>
        {children}
      </div>
    </Section>
  )
}
