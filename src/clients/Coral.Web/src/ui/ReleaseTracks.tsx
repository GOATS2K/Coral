import { useAtomValue } from 'jotai'
import { Fragment, useEffect, useRef, useState, type ReactNode } from 'react'
import { Link } from 'react-router'
import type { SimpleAlbum } from '../api/client'
import { keys, loadRelease } from '../api/queries'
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
 * A release and its tracks in the artist page's list view, one release after the other, every one open. Its head stays
 * in view while its tracks scroll. by: the line's first part, for releases by other artists ("Charli Brix"); own releases start with the year, since
 * the type is the heading above them. page: the page of the artist's discography request the release is on.
 */
export function ReleaseTracks({ release, artistId, by, page }: { release: SimpleAlbum; artistId: string; by?: string; page: number }) {
  // Blocks load their tracks when they come near the window, so 300 releases open as fast as 3.
  const ref = useRef<HTMLElement>(null)
  const [near, setNear] = useState(false)
  useEffect(() => {
    const el = ref.current
    if (near || !el) return
    const io = new IntersectionObserver((e) => { if (e.some((x) => x.isIntersecting)) setNear(true) }, { rootMargin: '1200px' })
    io.observe(el)
    return () => io.disconnect()
  }, [near])
  // A near block loads its page of 20 releases with their tracks, so the blocks after it come with the same request.
  const album = useServer(keys.album(release.id), () => loadRelease(artistId, release.id, page), { enabled: near })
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
      {!a && Array.from({ length: release.trackCount || 6 }, (_, i) => <div key={i} className="rt-skeleton" aria-hidden="true" />)}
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

  // The head scrolls away, and a small bar takes its place at the top while the tracks go on.
  const link = (children: ReactNode, props = {}) => <Link to={`/albums/${release.id}`} aria-label={`${release.name}, ${details}`} {...props}>{children}</Link>
  return (
    // Off screen, the block keeps the height of its tracks (52 each) under the line, so the scroll bar stays still.
    <section ref={ref} className="release-block" aria-label={release.name}
      style={{ containIntrinsicSize: `auto ${160 + 52 * (a?.tracks.length ?? (release.trackCount || 6))}px` }}>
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
