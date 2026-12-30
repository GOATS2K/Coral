import { usePlaylists } from '../api/queries'
import { useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState, type DragEvent } from 'react'
import { Link } from 'react-router'
import { trackArtists, trackArtwork } from '../lib/albums'
import { duration, timeWidth } from '../lib/format'
import { playerMenu } from '../lib/menus'
import { playingFrom } from '../lib/playingFrom'
import type { Track } from '../api/client'
import { openMenuAt, openMenuAtPointer, type MenuSpec } from '../state/menu'
import * as engine from '../player/engine'
import {
  albumsAtom, bufferingAtom, cantPlayAtom, contextAtom, currentAtom, durationAtom, nowPlayingOpenAtom, pausedAtom, playerErrorAtom, positionAtom,
  repeatAtom, shuffleAtom, volumeAtom,
} from '../state/atoms'
import { Cover } from './Cover'
import { EndTime } from './EndTime'
import * as I from './icons'
import { Slider } from './Slider'
import { TrackSubtitle } from './TrackRow'
import { PlayOnButton } from './PlayOn'
import { playingOnAtom } from '../state/remote'
import { startTrackDrag } from '../state/trackDrag'
import { tuneArtist, tuneNowAtom, tuneTitle } from '../state/tracklist'
import { useTuneMarks } from './Tracklist'

function Seek() {
  const position = useAtomValue(positionAtom)
  const length = useAtomValue(durationAtom)
  const { marks, nameAt } = useTuneMarks()
  return (
    <div className="seekrow">
      <span className="num" style={{ textAlign: 'right', width: timeWidth(length) }}>{duration(position)}</span>
      <Slider value={position} max={length} onChange={engine.seek} label="Seek" step={5} marks={marks} nameAt={nameAt}
        valueText={`${duration(position)} of ${duration(length)}`} />
      <EndTime position={position} length={length} width={timeWidth(length)} />
    </div>
  )
}

/** `shared`: on a shared album, the track's menu there. No links and no other devices. */
export function PlayerBar({ shared }: { shared?: (t: Track) => MenuSpec }) {
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  const cantPlay = useAtomValue(cantPlayAtom)
  const paused = useAtomValue(pausedAtom)
  const buffering = useAtomValue(bufferingAtom)
  const error = useAtomValue(playerErrorAtom)
  const shuffle = useAtomValue(shuffleAtom)
  const repeat = useAtomValue(repeatAtom)
  const volume = useAtomValue(volumeAtom)
  const [open, setOpen] = useAtom(nowPlayingOpenAtom)
  const [lastVolume, setLastVolume] = useState(0.8)
  const playingOn = useAtomValue(playingOnAtom)
  const context = useAtomValue(contextAtom)
  const playlists = usePlaylists()
  const track = current?.track
  const tune = useAtomValue(tuneNowAtom)
  // Nothing queued yet: no bar at all (the shell drops its inset too).
  if (!track) return null
  // The title and the cover drag the playing track to a playlist (the mix itself while a mix plays).
  const onDragStart = (e: DragEvent) => startTrackDrag(e, [track])

  return (
    <div className="player" role="region" aria-label="Player">
      <div className="now" onContextMenu={(e) => openMenuAtPointer((shared ?? playerMenu)(track), e)}>
        {/* Artwork → album, title → where playback started, each artist → their page, ··· → the menu. */}
        {shared ? <><span className="art"><Cover artwork={trackArtwork(track, albums)} alt="" size="small" className="" /></span>
          <div style={{ minWidth: 0 }}><b className="ell">{track.title}</b><div className="ell share-artist">{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span> : trackArtists(track)}</div></div>
        </> : <>
        <Link to={`/albums/${(tune?.track ?? track).album.id}`} className="art" onDragStart={onDragStart}>
          <Cover artwork={tune ? (tune.track ? trackArtwork(tune.track, albums) : null) : trackArtwork(track, albums)} alt={`Cover of ${(tune?.track ?? track).album.name}`} size="small" className="" />
        </Link>
        <div style={{ minWidth: 0, position: 'relative' }}>
          {tune ? <Link to={`/mixes/${track.id}`} className="tl-now ell" onDragStart={onDragStart}>{tuneTitle(tune)}</Link>
            : <PlayingFromTitle track={track} from={playingFrom(track, context, albums, playlists)} onDragStart={onDragStart} />}
          <div className="ell" style={{ fontSize: 13, lineHeight: '18px', color: 'var(--secondary)' }}>{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span>
            : tune ? <Link to={`/mixes/${track.id}`}>{tune.maybe && <span className="tl-maybe">Maybe</span>}{[tuneArtist(tune), track.title].filter(Boolean).join(' · ')}</Link> : <TrackSubtitle track={track} />}</div>
        </div>
        <button className="ib dim" aria-label={`More options for ${track.title}`} aria-haspopup="menu"
          onClick={(e) => openMenuAt(playerMenu(track), e.currentTarget, null, e.detail === 0)}><I.More size={18} /></button>
        </>}
      </div>
      <div className="centre">
        <div className="controls">
          <button className={`ib ${shuffle ? 'on' : 'dim'}`} aria-label="Shuffle" aria-pressed={shuffle} onClick={() => engine.setShuffle(!shuffle)}><I.Shuffle /></button>
          <button className="ib" aria-label="Previous track" disabled={!track} onClick={engine.previous}><I.Previous size={20} /></button>
          <button className="pp" aria-label={paused ? 'Play' : 'Pause'} disabled={!track} onClick={engine.toggle} aria-busy={buffering}>
            {paused ? <I.Play size={18} /> : <I.Pause size={18} />}
          </button>
          <button className="ib" aria-label="Next track" disabled={!track} onClick={() => engine.next()}><I.Next size={20} /></button>
          <button className={`ib ${repeat !== 'off' ? 'on' : 'dim'}`} aria-label={`Repeat ${repeat === 'one' ? 'one' : repeat === 'all' ? 'all' : 'off'}`}
            aria-pressed={repeat !== 'off'} onClick={engine.cycleRepeat}><I.Repeat one={repeat === 'one'} /></button>
        </div>
        {error ? <div className="error" role="status">{error}</div> : <Seek />}
      </div>
      <div className="right">
        {!shared && <PlayOnButton />}
        {!shared && <button className="ib dim" aria-label="Up next" aria-pressed={open} onClick={() => setOpen(!open)}><I.UpNext size={20} /></button>}
        {/* The playing device's volume, when it has one (the iPhone doesn't). */}
        {(!playingOn || playingOn.supportsVolume) && (
          <>
            <button className="ib dim vol" aria-label={volume ? 'Mute' : 'Unmute'}
              onClick={() => { if (volume) { setLastVolume(volume); engine.setVolume(0) } else engine.setVolume(lastVolume) }}>
              <I.Volume size={20} muted={volume === 0} />
            </button>
            <Slider live className="volume vol" value={volume} max={1} onChange={engine.setVolume} label="Volume" valueText={`${Math.round(volume * 100)}%`} />
          </>
        )}
        {/* Expand (full-window Now playing) is hidden on web. */}
      </div>
    </div>
  )
}

/** The title links to where playback started; hovering or focusing it shows "Playing from …" (none for the album fallback). */
function PlayingFromTitle({ track, from, onDragStart }: { track: { title: string }; from: { to: string; name: string | null }; onDragStart: (e: DragEvent) => void }) {
  const [shown, setShown] = useState(false)
  const timer = useRef<ReturnType<typeof setTimeout>>(undefined)
  const hide = () => { clearTimeout(timer.current); setShown(false) }
  useEffect(() => () => clearTimeout(timer.current), [])
  const label = from.name ? `Playing from ${from.name}` : null
  return (
    <>
      <Link to={from.to} className="title ell" onDragStart={(e) => { hide(); onDragStart(e) }} {...(label ? { 'aria-description': label } : {})}
        onMouseEnter={() => { clearTimeout(timer.current); timer.current = setTimeout(() => setShown(true), 500) }} onMouseLeave={hide}
        onFocus={(e) => e.currentTarget.matches(':focus-visible') && setShown(true)} onBlur={hide} onClick={hide}>{track.title}</Link>
      {label && shown && <div className="tip" aria-hidden="true">{label}</div>}
    </>
  )
}

/** Narrow: the 56px glass pill with a 2px progress line. */
export function MiniPlayer({ shared }: { shared?: boolean }) {
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  const cantPlay = useAtomValue(cantPlayAtom)
  const paused = useAtomValue(pausedAtom)
  const position = useAtomValue(positionAtom)
  const length = useAtomValue(durationAtom)
  const tune = useAtomValue(tuneNowAtom)
  if (!current) return null
  const t = current.track
  return (
    <div className="mini" role="region" aria-label="Player">
      <div className="progress" aria-hidden="true" style={{ width: `${length ? (position / length) * 100 : 0}%` }} />
      <Cover artwork={tune ? (tune.track ? trackArtwork(tune.track, albums) : null) : trackArtwork(t, albums)} alt={`Cover of ${(tune?.track ?? t).album.name}`} size="small" className="mini-art" />
      {shared ? <div className="t"><b className="ell">{t.title}</b><i className="ell">{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span> : trackArtists(t)}</i></div>
      : <Link to="/now-playing" className="t" style={{ textDecoration: 'none' }}>
        <b className="ell">{tune ? tuneTitle(tune) : t.title}</b>
        <i className="ell">{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span>
          : tune ? <>{tune.maybe && <span className="tl-maybe">Maybe</span>}{[tuneArtist(tune), t.title].filter(Boolean).join(' · ')}</>
          : trackArtists(t)}</i>
      </Link>}
      <button className="ib lg" aria-label={paused ? 'Play' : 'Pause'} onClick={engine.toggle}>{paused ? <I.Play size={20} /> : <I.Pause size={20} />}</button>
      <button className="ib lg" aria-label="Next track" onClick={() => engine.next()}><I.Next size={20} /></button>
    </div>
  )
}
