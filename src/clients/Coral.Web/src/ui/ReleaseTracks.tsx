import { useAtomValue } from 'jotai'
import { Fragment, useEffect, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Link } from 'react-router'
import { api, get, type SimpleAlbum } from '../api/client'
import { keys } from '../api/queries'
import { rememberAlbums } from '../lib/albums'
import { artistLine, isCompilation, plural, totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { useStuck } from '../lib/stuck'
import { trackMenu } from '../lib/menus'
import { albumOrder, byDisc } from '../lib/tracks'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { Cover } from './Cover'
import * as I from './icons'
import { TrackRow, TrackSubtitle } from './TrackRow'

/** The heads stick under the top bar and the discography bar (64 + 56; phones: under the 52 bar). */
const headTop = () => window.matchMedia('(max-width: 767px)').matches ? 52 : 120

/**
 * A release and its tracks on the artist page.
 * block: the list view, one release after the other, every one open; its head stays in view while its tracks scroll.
 * side: the grid view on big screens, the column beside the covers. sheet: the grid view on phones, a sheet from below.
 * by: the line's first part, for releases by other artists ("Charli Brix"); own releases start with the year, since
 * the type is the heading above them.
 */
export function ReleaseTracks({ release, variant, by, onClose }: {
  release: SimpleAlbum; variant: 'block' | 'side' | 'sheet'; by?: string; onClose?: () => void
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
  const playingHere = context?.kind === 'album' && context.id === release.id
  const length = tracks.reduce((s, t) => s + t.durationInSeconds, 0)
  const first = variant === 'side' ? by ?? artistLine(release.artists, release.type) : by
  const details = [first, release.releaseYear || null, a && plural(tracks.length, 'track'), length ? totalLength(length) : null].filter(Boolean).join(' · ')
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
                subtitle={a && (compilation || t.artists.some((x) => x.role === 'Main' && !a.artists.some((y) => y.id === x.id))) ? <TrackSubtitle track={t} /> : undefined}
                onPlay={() => engine.playTracks(tracks, i, ctx)} />
            )
          })}
        </Fragment>
      ))}
    </div>
  )

  if (variant === 'block') {
    return (
      <section ref={ref} className="release-block" aria-label={release.name}>
        <div ref={headMark} className="stuck-mark" />
        <div className={`rb-head${headStuck ? ' stuck' : ''}`}>
          {/* The row (cover, title, line) is one link to the album page, so a tap anywhere on it opens the album. */}
          <Link to={`/albums/${release.id}`} className="rb-link" aria-label={`${release.name}, ${details}`}>
            <span className="rb-art"><Cover artwork={release.artworks} alt="" /></span>
            <span className="rt-title">
              <h3 className="ell">{release.name}</h3>
              <span className="details num ell">{details}</span>
            </span>
          </Link>
          {/* A glass circle: the header's Play is the one accent Play on the page. */}
          <button className="ib lg glass" aria-label={playing ? `Pause ${release.name}` : `Play ${release.name}`} onClick={play} disabled={!a}>
            {playing ? <I.Pause /> : <I.Play />}
          </button>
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
          <span className="details num">{details}</span>
        </div>
        <button className="ib glass" aria-label="Close" onClick={onClose}><I.Close /></button>
      </div>
      {buttons}
      {list}
    </section>
  )
}
