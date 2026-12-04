import { useAtomValue } from 'jotai'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import type { Track } from '../api/client'
import { trackArtwork } from '../lib/albums'
import { duration } from '../lib/format'
import { albumsAtom, pausedAtom } from '../state/atoms'
import { Cover } from './Cover'
import { Bars, More, Play } from './icons'

export interface TrackRowProps {
  track: Track
  /** The number column (album pages); otherwise a 40px cover. */
  number?: number
  /** Subtitle under the title; omit for none (album rows of a single-artist album). */
  subtitle?: ReactNode
  playing: boolean
  onPlay: () => void
  onMore?: (anchor: HTMLElement) => void
  /** Leading content (the queue's drag handle). */
  lead?: ReactNode
  /** Extra row props (drag and drop). */
  rowProps?: React.HTMLAttributes<HTMLDivElement> & { draggable?: boolean }
  className?: string
  alwaysShowMore?: boolean
}

/** 52px rows: hover turns the number into ▶ and shows ···; the playing row has an accent title and bars. */
export function TrackRow({ track, number, subtitle, playing, onPlay, onMore, lead, rowProps, className = '', alwaysShowMore }: TrackRowProps) {
  const paused = useAtomValue(pausedAtom)
  const albums = useAtomValue(albumsAtom)
  return (
    <div
      role="listitem"
      className={`tr${playing ? ' playing' : ''} ${className}`}
      onDoubleClick={onPlay}
      onKeyDown={(e) => e.key === 'Enter' && e.target === e.currentTarget && onPlay()}
      tabIndex={0}
      aria-label={track.title}
      {...rowProps}
    >
      {lead}
      {number !== undefined ? (
        <span className="n num">
          {playing ? <Bars paused={paused} /> : <span className="idx">{number}</span>}
          {!playing && <button className="play" aria-label={`Play ${track.title}`} onClick={onPlay}><Play size={14} /></button>}
        </span>
      ) : (
        <button className="thumb" aria-label={`Play ${track.title}`} onClick={onPlay}>
          <Cover artwork={trackArtwork(track, albums)} alt="" size="small" className="" />
          {playing && <Bars paused={paused} />}
        </button>
      )}
      <div className="t">
        <b className="ell">{track.title}</b>
        {subtitle && <i className="ell">{subtitle}</i>}
      </div>
      <span className="d num">{duration(track.durationInSeconds)}</span>
      <button className="ib more" aria-label={`More options for ${track.title}`} style={alwaysShowMore ? { opacity: 1 } : undefined}
        onClick={(e) => onMore?.(e.currentTarget)}><More size={18} /></button>
    </div>
  )
}

/** "Lenzman" or "Lenzman · Earth Tones", with links. */
export function TrackSubtitle({ track, album }: { track: Track; album?: boolean }) {
  const main = track.artists.filter((a) => a.role === 'Main')
  const artists = main.length ? main : track.artists
  return (
    <>
      {artists.map((a, i) => (
        <span key={a.id}>{i > 0 && ', '}<Link to={`/artists/${a.id}`} onClick={(e) => e.stopPropagation()}>{a.name}</Link></span>
      ))}
      {album && <> · <Link to={`/albums/${track.album.id}`}>{track.album.name}</Link></>}
    </>
  )
}
