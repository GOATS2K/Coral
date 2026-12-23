import { useAtomValue } from 'jotai'
import { Fragment, useEffect, useRef, useState, type ReactNode } from 'react'
import { createPortal } from 'react-dom'
import { Link } from 'react-router'
import { api, get, type SimpleAlbum } from '../api/client'
import { keys } from '../api/queries'
import { rememberAlbums } from '../lib/albums'
import { andList, isCompilation, plural, totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { useStuck } from '../lib/stuck'
import { useFavouriteOf } from '../lib/favourite'
import { albumMenu, trackMenu } from '../lib/menus'
import { openMenuAt } from '../state/menu'
import { albumOrder, byDisc } from '../lib/tracks'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { Cover } from './Cover'
import * as I from './icons'
import { TrackRow, TrackSubtitle } from './TrackRow'

/** The heads stick under the top bar and the discography bar (64 + 56; phones: under the 52 bar). */
const headTop = () => window.matchMedia('(max-width: 767px)').matches ? 52 : 120

const sameArtists = (x: { id: string }[], y: { id: string }[]) => x.length === y.length && x.every((m) => y.some((n) => n.id === m.id))

/**
 * A release and its tracks on the artist page.
 * block: the list view, one release after the other, every one open; its head stays in view while its tracks scroll.
 * side: the grid view on big screens, the column beside the covers. sheet: the grid view on phones, a sheet from below.
 * by: the line's first part, for releases by other artists ("Charli Brix"); own releases start with the year, since
 * the type is the heading above them.
 */
export function ReleaseTracks({ release, artistId, variant, by, onClose }: {
  release: SimpleAlbum; artistId: string; variant: 'block' | 'side' | 'sheet'; by?: string; onClose?: () => void
}) {
  // Blocks load their tracks when they come near the window, so 300 releases open as fast as 3.
  const ref = useRef<HTMLElement>(null)
  const [near, setNear] = useState(variant !== 'block')
  useEffect(() => {
    const el = ref.current
    if (near || !el) return
    const io = new IntersectionObserver((e) => { if (e.some((x) => x.isIntersecting)) setNear(true) }, { rootMargin: '1200px' })
    io.observe(el)
    return () => io.disconnect()
  }, [near])
  const album = useServer(keys.album(release.id), async () => {
    const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId: release.id } } }))
    rememberAlbums([a])
    return a
  }, { enabled: near })
  const { mark: headMark, stuck: headStuck } = useStuck(headTop)
  const current = useAtomValue(currentAtom)
  const context = useAtomValue(contextAtom)
  const paused = useAtomValue(pausedAtom)
  const a = album.data?.id === release.id ? album.data : undefined
  const tracks = a ? albumOrder(a.tracks) : []
  const discs = byDisc(tracks)
  const compilation = a ? isCompilation(a) : false
  const ctx = { kind: 'album' as const, id: release.id }
  // Whose tracks need no name: the page's artist alone, or in "Featured in" and the like the album's artists (by names them).
  const implied = by ? a?.artists ?? [] : [{ id: artistId }]
  const others = by ? [] : release.artists.filter((x) => x.id !== artistId)
  const playingHere = context?.kind === 'album' && context.id === release.id
  const length = tracks.reduce((s, t) => s + t.durationInSeconds, 0)
  const first = by ?? (others.length ? `with ${andList(others.map((x) => x.name))}` : null)
  const details = [first, release.releaseYear || null, a && plural(tracks.length, 'track'), length ? totalLength(length) : null].filter(Boolean).join(' · ')
  const [liked, toggleLiked] = useFavouriteOf('album', release.id, release.favorited)
  // The same line on screen, with a link for each artist.
  const named = by ? release.artists.filter((x) => !isCompilation(release) && x.id !== artistId) : others
  const line = (
    <span className="details num rb-details">
      {named.length > 0 && <>{by ? '' : 'with '}{named.map((x, i) => (
        <Fragment key={x.id}>{i > 0 && (i === named.length - 1 ? ' & ' : ', ')}<Link to={`/artists/${x.id}`}>{x.name}</Link></Fragment>
      ))} · </>}
      {named.length ? details.slice((first ?? '').length + 3) : details}
    </span>
  )
  const play = () => playingHere ? engine.toggle() : engine.playTracks(tracks, 0, ctx, false)
  const playing = playingHere && !paused

  const list = (
    <div className="rt-list" role="list">
      {!a && variant === 'block' && Array.from({ length: 6 }, (_, i) => <div key={i} className="rt-skeleton" aria-hidden="true" />)}
      {discs.map((d) => (
        <Fragment key={d.disc}>
          {discs.length > 1 && <h4 className="disc">Disc {d.disc}</h4>}
          {d.tracks.map((t) => {
            const i = tracks.indexOf(t)
            return (
              <TrackRow key={t.id} track={t} number={t.trackNumber ?? 0} playing={current?.track.id === t.id} clickToPlay
                menu={() => trackMenu(t)}
                subtitle={a && (compilation || !sameArtists(t.artists.filter((x) => x.role === 'Main'), implied)) ? <TrackSubtitle track={t} /> : undefined}
                onPlay={() => engine.playTracks(tracks, i, ctx)} />
            )
          })}
        </Fragment>
      ))}
    </div>
  )

  if (variant === 'block') {
    // The head scrolls away, and a small bar takes its place at the top while the tracks go on.
    const link = (children: ReactNode, props = {}) => <Link to={`/albums/${release.id}`} aria-label={`${release.name}, ${details}`} {...props}>{children}</Link>
    return (
      <section ref={ref} className="release-block" aria-label={release.name}>
        <div className="rb-line">
          {link(<Cover artwork={release.artworks} alt="" className="art" />, { className: 'rb-art', tabIndex: -1 })}
          <div className="meta">
            <h3>{link(release.name)}</h3>
            {line}
            {/* Wide screens: beside the title, where the mouse is. Phones: a circle at the right, under the thumb. */}
            <div className="rb-play">
              <button className="ib glass" title={playing ? 'Pause' : 'Play'} aria-label={playing ? `Pause ${release.name}` : `Play ${release.name}`} onClick={play} disabled={!a}>{playing ? <I.Pause size={18} /> : <I.Play size={18} />}</button>
              <button className="ib" title="Shuffle" aria-label={`Shuffle ${release.name}`} onClick={() => engine.playTracks(tracks, 0, ctx, true)} disabled={!a}><I.Shuffle size={18} /></button>
              <button className={`ib${liked ? ' on' : ''}`} title={liked ? 'Remove from favourites' : 'Add to favourites'} aria-label={liked ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={liked} onClick={() => void toggleLiked()}><I.Heart size={18} filled={liked} /></button>
              <button className="ib" title="More options" aria-label={`More options for ${release.name}`} aria-haspopup="menu" onClick={(e) => openMenuAt(albumMenu(release), e.currentTarget, null, e.detail === 0)}><I.More size={18} /></button>
            </div>
          </div>
          <button className="ib lg glass rb-circle" aria-label={playing ? `Pause ${release.name}` : `Play ${release.name}`} onClick={play} disabled={!a}>{playing ? <I.Pause /> : <I.Play />}</button>
        </div>
        <div ref={headMark} className="stuck-mark" />
        <div className="rb-mini" aria-hidden="true">
          <div className={headStuck ? 'on' : ''}>
            {link(<><Cover artwork={release.artworks} alt="" className="rb-mini-art" /><b className="ell">{release.name}</b></>, { className: 'rb-link', tabIndex: -1 })}
            <button className="ib lg glass" onClick={play} tabIndex={-1}>{playing ? <I.Pause /> : <I.Play />}</button>
          </div>
        </div>
        {list}
      </section>
    )
  }

  const buttons = (
    <div className="rt-buttons">
      <button className="pill accent" onClick={play} disabled={!a}>{playing ? <><I.Pause />Pause</> : <><I.Play />Play</>}</button>
      <button className="pill" onClick={() => engine.playTracks(tracks, 0, ctx, true)} disabled={!a}><I.Shuffle />Shuffle</button>
      {variant === 'side' && <Link className="pill text" to={`/albums/${release.id}`}>Go to album</Link>}
    </div>
  )

  if (variant === 'sheet') {
    // On the body, so it covers the tab bar and mini player as an iOS sheet does.
    return createPortal(
      <>
        <div className="sheet-scrim" aria-hidden="true" onClick={onClose} />
        <section className="release-sheet" role="dialog" aria-modal="true" aria-label={release.name}>
          <div className="grabber" aria-hidden="true" />
          {/* The whole top opens the album page. */}
          <Link className="rs-top" to={`/albums/${release.id}`} aria-label={`${release.name}, ${details}`}>
            <Cover artwork={release.artworks} alt="" className="rs-art" />
            <h3>{release.name}</h3>
            <span className="details num">{details}</span>
          </Link>
          {buttons}
          {list}
        </section>
      </>,
      document.body,
    )
  }

  return (
    <section className="release-tracks side" aria-label={release.name}>
      <div className="rt-head">
        <Cover artwork={release.artworks} alt="" className="rt-art" />
        <div className="rt-title">
          <h3 className="ell">{release.name}</h3>
          {line}
        </div>
        <button className="ib glass" aria-label="Close" onClick={onClose}><I.Close /></button>
      </div>
      {buttons}
      {list}
    </section>
  )
}
