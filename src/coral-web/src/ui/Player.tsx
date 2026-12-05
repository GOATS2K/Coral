import { useAtom, useAtomValue } from 'jotai'
import { useState } from 'react'
import { Link } from 'react-router'
import { useFavourite } from '../lib/favourite'
import { trackArtwork } from '../lib/albums'
import { duration } from '../lib/format'
import { trackMenu } from '../lib/menus'
import { openMenuAtPointer } from '../state/menu'
import * as engine from '../player/engine'
import {
  albumsAtom, bufferingAtom, cantPlayAtom, currentAtom, durationAtom, nowPlayingOpenAtom, pausedAtom, playerErrorAtom, positionAtom,
  repeatAtom, shuffleAtom, volumeAtom,
} from '../state/atoms'
import { Cover } from './Cover'
import * as I from './icons'
import { Slider } from './Slider'
import { TrackSubtitle } from './TrackRow'
import { PlayOnButton } from './PlayOn'
import { playingOnAtom } from '../state/remote'

function Seek() {
  const position = useAtomValue(positionAtom)
  const length = useAtomValue(durationAtom)
  return (
    <div className="seekrow">
      <span className="num" style={{ textAlign: 'right' }}>{duration(position)}</span>
      <Slider value={position} max={length} onChange={engine.seek} label="Seek" step={5}
        valueText={`${duration(position)} of ${duration(length)}`} />
      <span className="num">-{duration(Math.max(0, length - position))}</span>
    </div>
  )
}

export function PlayerBar() {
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
  const track = current?.track
  const [fav, toggleFav] = useFavourite(track?.id, track?.favorited ?? false)
  // Nothing queued yet: no bar at all (the shell drops its inset too).
  if (!track) return null

  return (
    <div className="player" role="region" aria-label="Player">
      <div className="now" onContextMenu={track ? (e) => openMenuAtPointer(trackMenu(track), e) : undefined}>
        {track && (
          <>
            <Cover artwork={trackArtwork(track, albums)} alt={`Cover of ${track.album.name}`} size="small" className="" />
            <div style={{ minWidth: 0 }}>
              <b className="ell">{track.title}</b>
              <div className="ell" style={{ fontSize: 13, lineHeight: '18px', color: 'var(--secondary)' }}>{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span>
                : playingOn ? <span className="on-device"><I.DeviceGlyph kind={playingOn.kind} size={14} />{playingOn.name}</span> : <TrackSubtitle track={track} />}</div>
            </div>
            <button className="ib dim" aria-label={fav ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={fav}
              style={fav ? { color: 'var(--accent-text)' } : undefined} onClick={() => void toggleFav()}><I.Heart filled={fav} /></button>
          </>
        )}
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
        <PlayOnButton />
        <button className="ib dim" aria-label="Up next" aria-pressed={open} onClick={() => setOpen(!open)}><I.UpNext size={20} /></button>
        {/* The playing device's volume, when it has one (the iPhone doesn't). */}
        {(!playingOn || playingOn.supportsVolume) && (
          <>
            <button className="ib dim vol" aria-label={volume ? 'Mute' : 'Unmute'}
              onClick={() => { if (volume) { setLastVolume(volume); engine.setVolume(0) } else engine.setVolume(lastVolume) }}>
              <I.Volume size={20} muted={volume === 0} />
            </button>
            <Slider className="volume vol" value={volume} max={1} onChange={engine.setVolume} label="Volume" valueText={`${Math.round(volume * 100)}%`} />
          </>
        )}
        {/* Expand (full-window Now playing) stays hidden on web until it has a board. */}
      </div>
    </div>
  )
}

/** Narrow: the 56px glass pill with a 2px progress line. */
export function MiniPlayer() {
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  const cantPlay = useAtomValue(cantPlayAtom)
  const paused = useAtomValue(pausedAtom)
  const position = useAtomValue(positionAtom)
  const length = useAtomValue(durationAtom)
  const playingOn = useAtomValue(playingOnAtom)
  if (!current) return null
  const t = current.track
  return (
    <div className="mini" role="region" aria-label="Player">
      <div className="progress" aria-hidden="true" style={{ width: `${length ? (position / length) * 100 : 0}%` }} />
      <Cover artwork={trackArtwork(t, albums)} alt={`Cover of ${t.album.name}`} size="small" className="mini-art" />
      <Link to="/now-playing" className="t" style={{ textDecoration: 'none' }}>
        <b className="ell">{t.title}</b>
        <i className="ell">{cantPlay ? <span className="cant-play">Can’t play this track · skipping</span>
          : playingOn ? <span className="on-device"><I.DeviceGlyph kind={playingOn.kind} size={12} />{playingOn.name}</span> : t.artists.filter((a) => a.role === 'Main').map((a) => a.name).join(', ') || t.artists[0]?.name}</i>
      </Link>
      <button className="ib lg" aria-label={paused ? 'Play' : 'Pause'} onClick={engine.toggle}>{paused ? <I.Play size={20} /> : <I.Pause size={20} />}</button>
      <button className="ib lg" aria-label="Next track" onClick={() => engine.next()}><I.Next size={20} /></button>
    </div>
  )
}
