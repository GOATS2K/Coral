import { useAtomValue } from 'jotai'
import { useEffect, useRef, useState } from 'react'
import { Link, Navigate, useNavigate } from 'react-router'
import { art, type Track } from '../api/client'
import { CoverImage } from '../ui/Cover'
import { trackArtists, trackArtwork } from '../lib/albums'
import { useFavourite } from '../lib/favourite'
import { duration } from '../lib/format'
import { EndTime } from '../ui/EndTime'
import { useWindowed } from '../lib/windowed'
import { queueMenu, trackMenu } from '../lib/menus'
import { openMenuAt, type MenuSpec } from '../state/menu'
import * as engine from '../player/engine'
import {
  albumsAtom, autoplayAtom, currentAtom, durationAtom, indexAtom, interludeAtom, moreLikeThisAtom, moreLikeThisForAtom, cantPlayAtom, pausedAtom, positionAtom, queueAtom,
  repeatAtom, shuffleAtom,
} from '../state/atoms'
import * as I from '../ui/icons'
import { Slider } from '../ui/Slider'
import { TrackRow, TrackSubtitle } from '../ui/TrackRow'
import { PlayOnButton } from '../ui/PlayOn'
import { CrossfadeCover, TrackSwap } from '../ui/TrackChange'
import { EmptyLine } from '../ui/States'
import { UpNextEmpty } from '../ui/NowPlaying'
import { useTuneMarks } from '../ui/Tracklist'
import { playerKnownAtom } from '../state/remote'
import { tuneArtist, tuneNowAtom, tuneTitle } from '../state/tracklist'

/**
 * Narrow Now playing: full-bleed art with close and ···, title, artist and heart, the seek bar,
 * five controls, then one list: Up next (the whole queue, the playing row in accent) and More like this with ∞ and
 * Show more. Scrolled past the controls, a compact header keeps the track and Play/Pause in view.
 * `shared`: on a shared album. No favourites, other devices, links or More like this.
 */
export function NowPlayingPage({ shared }: { shared?: { home: string; menu: (t: Track, playing?: boolean) => MenuSpec } }) {
  const current = useAtomValue(currentAtom)
  const interlude = useAtomValue(interludeAtom)
  const albums = useAtomValue(albumsAtom)
  const queue = useAtomValue(queueAtom)
  const index = useAtomValue(indexAtom)
  const recs = useAtomValue(moreLikeThisAtom)
  const recsFor = useAtomValue(moreLikeThisForAtom)
  const cantPlay = useAtomValue(cantPlayAtom)
  const paused = useAtomValue(pausedAtom)
  const shuffle = useAtomValue(shuffleAtom)
  const repeat = useAtomValue(repeatAtom)
  const position = useAtomValue(positionAtom)
  const length = useAtomValue(durationAtom)
  const { marks } = useTuneMarks()
  const autoplay = useAtomValue(autoplayAtom)
  const [shown, setShown] = useState({ id: '', n: 10 })
  const [compact, setCompact] = useState(false)
  const ref = useRef<HTMLDivElement>(null)
  const navigate = useNavigate()
  const track = current?.track
  const known = useAtomValue(playerKnownAtom)
  const tune = useAtomValue(tuneNowAtom)
  const [fav, toggleFav] = useFavourite(track?.id, track?.favorited ?? false)
  const { shown: rows, sentinel } = useWindowed(queue, queue.length)

  useEffect(() => {
    const el = ref.current?.closest('.content')
    if (!el) return
    el.scrollTop = 0
    const on = () => {
      const controls = ref.current?.querySelector<HTMLElement>('.npp-controls')
      setCompact(!!controls && el.scrollTop > controls.offsetTop - 40)
    }
    el.addEventListener('scroll', on, { passive: true })
    return () => el.removeEventListener('scroll', on)
  }, [])
  useEffect(() => { document.title = track ? `${track.title} · Coral` : 'Coral' }, [track])

  // A deep link or reload: wait for the hub's first answer before deciding there's nothing playing.
  if (!track && shared) return <Navigate to={shared.home} replace />
  if (!track) return known ? <Navigate to="/" replace /> : null
  const n = shown.id === track.id ? shown.n : 10
  const cover = art(trackArtwork(track, albums), 'original')
  const close = () => void navigate(-1)
  const pp = (size: number) => (
    <button className="pp" style={{ width: size, height: size }} aria-label={paused ? 'Play' : 'Pause'} onClick={engine.toggle}>
      {paused ? <I.Play size={size / 2.4} /> : <I.Pause size={size / 2.4} />}
    </button>
  )

  return (
    <div className="npp" ref={ref}>
      <div className="npp-wash" aria-hidden="true" />
      {compact && (
        <div className="npp-compact">
          <button className="ib" aria-label="Close Now playing" onClick={close}><I.Down size={22} /></button>
          <CoverImage src={cover && art(trackArtwork(track, albums), 'small')} alt="" />
          <div className="t"><b className="ell">{track.title}</b><i className="ell">{trackArtists(track)}</i></div>
          {pp(44)}
          <div className="line" aria-hidden="true"><div style={{ width: `${length ? (position / length) * 100 : 0}%` }} /></div>
        </div>
      )}
      <div className="npp-art">
        <CrossfadeCover className="npp-cover" src={cover} alt={`Cover of ${track.album.name}`} />
        <div className="npp-buttons">
          <button className="ib lg" aria-label="Close Now playing" onClick={close}><I.Down size={22} /></button>
          <div className="group">
            {!shared && <PlayOnButton large />}
            <button className="ib lg" aria-label="More options" aria-haspopup="menu" onClick={(e) => openMenuAt(shared ? shared.menu(track, true) : trackMenu(track), e.currentTarget, null, e.detail === 0)}><I.More size={22} /></button>
          </div>
        </div>
      </div>
      <div className="npp-body">
        <div className="npp-title">
          <TrackSwap id={tune ? `${track.id}-${tune.id}` : track.id} style={{ flex: 1, minWidth: 0 }}>
            <h1>{tune ? tuneTitle(tune) : track.title}</h1>
            {cantPlay ? <span className="cant-play">Can’t play this track · skipping</span>
              : tune ? <Link to={`/mixes/${track.id}`}>{tune.maybe && <span className="tl-maybe">Maybe</span>}{[tuneArtist(tune), track.title].filter(Boolean).join(' · ')}</Link> : shared ? <span className="npp-artist">{trackArtists(track)}</span> : <Link to={`/artists/${track.artists.find((a) => a.role === 'Main')?.id ?? track.artists[0]?.id}`}>{trackArtists(track)}</Link>}
          </TrackSwap>
          {!shared && <button className="ib lg" aria-label={fav ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={fav}
            style={fav ? { color: 'var(--accent-text)' } : undefined} onClick={() => void toggleFav()}><I.Heart filled={fav} size={22} /></button>}
        </div>
        <div className="npp-seek">
          <Slider value={position} max={length} onChange={engine.seek} label="Seek" step={5} loaded marks={marks} valueText={`${duration(position)} of ${duration(length)}`} />
          <div className="times num"><span>{duration(position)}</span><EndTime position={position} length={length} /></div>
        </div>
        <div className="npp-controls">
          <button className={`ib lg ${shuffle ? 'on' : ''}`} aria-label="Shuffle" aria-pressed={shuffle} onClick={() => engine.setShuffle(!shuffle)}><I.Shuffle size={22} /></button>
          <button className="ib lg" aria-label="Previous track" onClick={engine.previous}><I.Previous size={26} /></button>
          {pp(58)}
          <button className="ib lg" aria-label="Next track" onClick={() => engine.next()}><I.Next size={26} /></button>
          <button className={`ib lg ${repeat !== 'off' ? 'on' : ''}`} aria-label={`Repeat ${repeat}`} aria-pressed={repeat !== 'off'} onClick={engine.cycleRepeat}>
            <I.Repeat one={repeat === 'one'} size={22} />
          </button>
        </div>

        {queue.length > 0 && (
          <>
            <div className="h2"><h2>Up next</h2></div>
            <div role="list" className="npp-list">
              {rows.map((q, i) => (
                <TrackRow key={q.key} track={q.track} number={i + 1} playing={i === index && !interlude} onPlay={() => engine.playIndex(i)} menu={() => shared ? shared.menu(q.track) : queueMenu(q)} noDrag={!!shared} clickToPlay={!!shared} />
              ))}
              {sentinel}
            </div>
            {index + 1 >= queue.length && <UpNextEmpty />}
          </>
        )}
        {!shared && <>
        <div className="h2" style={{ alignItems: 'center' }}>
          <h2>More like this</h2>
          <button className="ib autoplay" aria-label="Autoplay" aria-pressed={autoplay} onClick={() => engine.setAutoplay(!autoplay)}><I.Autoplay size={18} /></button>
        </div>
        {!recs.length && recsFor === track.id && <EmptyLine>Similar tracks appear here after Coral analyses this track.</EmptyLine>}
        <div role="list" className="npp-list">
          {recs.slice(0, n).map((t) => (
            <TrackRow key={t.id} track={t} playing={interlude?.track.id === t.id} subtitle={<TrackSubtitle track={t} album />} onPlay={() => engine.playInterlude(t)} menu={() => trackMenu(t)} />
          ))}
        </div>
        {recs.length > n && n < 90 && (
          <button className="link showmore" onClick={() => setShown({ id: track.id, n: n + 10 })}>Show more</button>
        )}
        </>}
      </div>
    </div>
  )
}
