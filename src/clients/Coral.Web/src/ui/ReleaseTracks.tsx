import { useAtomValue } from 'jotai'
import { Fragment, memo, useLayoutEffect, useRef, type ReactNode } from 'react'
import { Link } from 'react-router'
import type { SimpleAlbum } from '../api/client'
import { keys, loadRelease, queryClient } from '../api/queries'
import { andList, isCompilation, plural, totalLength } from '../lib/format'
import { useServer } from '../lib/hooks'
import { useStuck } from '../lib/stuck'
import { useFavouriteOf } from '../lib/favourite'
import { albumMenu, trackMenu } from '../lib/menus'
import { openMenuAt } from '../state/menu'
import { albumOrder, byDisc } from '../lib/tracks'
import { releaseHeight, tracksHeight } from '../lib/discography'
import * as engine from '../player/engine'
import { contextAtom, currentAtom, pausedAtom } from '../state/atoms'
import { Cover } from './Cover'
import * as I from './icons'
import { TrackRow, TrackSubtitle } from './TrackRow'
import { LoadError } from './States'

/** The heads stick under the top bar and the discography bar (64 + 56; phones: under the 52 bar). */
const headTop = () => window.matchMedia('(max-width: 767px)').matches ? 52 : 120

/**
 * The heights of the releases drawn in this session, by release and screen size. A release out of reach takes its
 * height from here, else from its tracks, so the page has its real length and Back finds the same place.
 */
const heights = new Map<string, number>()

const sameArtists = (x: { id: string }[], y: { id: string }[]) => x.length === y.length && x.every((m) => y.some((n) => n.id === m.id))

type ReleaseProps = {
  release: SimpleAlbum; artistId: string; by?: string; page: number; narrow: boolean
  /** Near enough to load its tracks, and to be drawn (lib/nearReleases.ts). */
  load: boolean; draw: boolean; observe: (el: HTMLElement | null) => (() => void) | undefined
}

/**
 * A release in the list. Out of reach it is one box of its height (the height it had when drawn, else the one its
 * tracks and discs give), so the page has its real length and Back finds the same place. Near the window it loads its
 * page of 20 releases with their tracks; nearer, it is drawn. So 300 releases open as fast as 3.
 */
export const ReleaseTracks = memo(function ReleaseTracks(props: ReleaseProps) {
  const { release, narrow, load, draw, observe } = props
  const heightKey = `${release.id}|${narrow ? 'narrow' : 'wide'}`
  const height = heights.get(heightKey) ?? releaseHeight(release, narrow)
  if (draw) return <ReleaseBlock {...props} heightKey={heightKey} reserve={height} />
  const box = <section ref={observe} data-id={release.id} className="release-block far" aria-label={release.name} style={{ height }} />
  return load ? <Loading {...props}>{box}</Loading> : box
})

/** The release's tracks, with the page of releases they come in (loadRelease). */
function useTracks({ release, artistId, page }: ReleaseProps) {
  return useServer(keys.album(release.id), () => loadRelease(artistId, release.id, page))
}

/** A release that loads its tracks before it is drawn. */
function Loading({ children, ...props }: ReleaseProps & { children: ReactNode }) {
  useTracks(props)
  return children
}

/** A drawn release: its line, the small bar, and its tracks (or their space while they load). */
function ReleaseBlock(props: ReleaseProps & { heightKey: string; reserve: number }) {
  const { release, artistId, by, page, observe, heightKey, reserve } = props
  const album = useTracks(props)
  const fetchTracks = () => queryClient.fetchQuery({ queryKey: keys.album(release.id), queryFn: () => loadRelease(artistId, release.id, page) })
  const ref = useRef<HTMLElement | null>(null)
  // Its drawn height, for when it is out of reach again.
  useLayoutEffect(() => {
    const el = ref.current
    if (!el) return
    const ro = new ResizeObserver(() => { const h = el.getBoundingClientRect().height; if (h) heights.set(heightKey, h) })
    ro.observe(el)
    return () => ro.disconnect()
  }, [heightKey])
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
  const count = a ? tracks.length : release.trackCount
  const details = [first, release.releaseYear || null, count ? plural(count, 'track') : null, length ? totalLength(length) : null].filter(Boolean).join(' · ')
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
  // Play and Shuffle load the tracks themselves when they aren't there yet.
  const loaded = async () => a ? tracks : albumOrder((await fetchTracks()).tracks)
  const play = async () => playingHere ? engine.toggle() : engine.playTracks(await loaded(), 0, ctx, false)
  const shuffle = async () => engine.playTracks(await loaded(), 0, ctx, true)
  const playing = playingHere && !paused

  const list = (
    <div className="rt-list" role="list">
      {!a && album.error && <LoadError message={album.error} retrying={album.loading} onRetry={album.reload} />}
      {/* Until the tracks come: the space they take, as one box. */}
      {!a && <div className="rt-skeleton" aria-hidden="true" style={{ height: tracksHeight(release) }} />}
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
    <section ref={(el) => { ref.current = el; return observe(el) }} data-id={release.id} className="release-block" aria-label={release.name}
      style={{ minHeight: a ? undefined : reserve }}>
      <div className="rb-line">
        {link(<Cover artwork={release.artworks} alt="" className="art" />, { className: 'rb-art', tabIndex: -1 })}
        <div className="meta">
          <h3>{link(release.name)}</h3>
          {line}
          {/* Wide screens: beside the title, where the mouse is. Phones: a circle at the right, under the thumb. */}
          <div className="rb-play">
            <button className="ib glass" title={playing ? 'Pause' : 'Play'} aria-label={playing ? `Pause ${release.name}` : `Play ${release.name}`} onClick={() => void play()}>{playing ? <I.Pause size={18} /> : <I.Play size={18} />}</button>
            <button className="ib" title="Shuffle" aria-label={`Shuffle ${release.name}`} onClick={() => void shuffle()}><I.Shuffle size={18} /></button>
            <button className={`ib${liked ? ' on' : ''}`} title={liked ? 'Remove from favourites' : 'Add to favourites'} aria-label={liked ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={liked} onClick={() => void toggleLiked()}><I.Heart size={18} filled={liked} /></button>
            <button className="ib" title="More options" aria-label={`More options for ${release.name}`} aria-haspopup="menu" onClick={(e) => openMenuAt(albumMenu(release), e.currentTarget, null, e.detail === 0)}><I.More size={18} /></button>
          </div>
        </div>
        <button className="ib lg glass rb-circle" aria-label={playing ? `Pause ${release.name}` : `Play ${release.name}`} onClick={() => void play()}>{playing ? <I.Pause /> : <I.Play />}</button>
      </div>
      <div ref={headMark} className="stuck-mark" />
      <div className="rb-mini" aria-hidden="true">
        <div className={headStuck ? 'on' : ''}>
          {link(<><Cover artwork={release.artworks} alt="" className="rb-mini-art" /><b className="ell">{release.name}</b></>, { className: 'rb-link', tabIndex: -1 })}
          <button className="ib lg glass" onClick={() => void play()} tabIndex={-1}>{playing ? <I.Pause /> : <I.Play />}</button>
        </div>
      </div>
      {list}
    </section>
  )
}
