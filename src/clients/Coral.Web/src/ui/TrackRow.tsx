import { useAtomValue } from 'jotai'
import type { ReactNode } from 'react'
import { Link } from 'react-router'
import type { Track } from '../api/client'
import { trackArtwork } from '../lib/albums'
import { duration } from '../lib/format'
import { bpmLabel, bpmText, keyLabel, keyText } from '../lib/musicalKey'
import { albumsAtom, keyNotationAtom, pausedAtom, showBpmAtom, showKeyAtom } from '../state/atoms'
import { Cover } from './Cover'
import { isMenuKey, openMenuAt, rowMenuProps, type MenuSpec } from '../state/menu'
import { Bars, More, Play, ThumbDown, ThumbUp } from './icons'
import { HoverTip } from './Tip'

export interface TrackRowProps {
  track: Track
  /** The number column (album pages); otherwise a 40px cover. 0 shows no number (untagged tracks). */
  number?: number
  /** Subtitle under the title; omit for none (album rows of a single-artist album). */
  subtitle?: ReactNode
  playing: boolean
  onPlay: () => void
  /** The row's menu: right-click, Shift+F10 or the Menu key; ··· only below 768px. */
  menu?: () => MenuSpec
  /** Leading content (the queue's drag handle). */
  lead?: ReactNode
  /** Extra row props (drag and drop). */
  rowProps?: React.HTMLAttributes<HTMLDivElement> & { draggable?: boolean }
  className?: string
  alwaysShowMore?: boolean
  /** Trailing content after the duration (More like this's + circle). */
  trail?: ReactNode
  /** One click plays (playlist More like this); other rows play on a double-click or the cover. */
  clickToPlay?: boolean
  /** A rated More like this row: a filled thumb before the duration, below 768px only. */
  rating?: 'Up' | 'Down' | null
}

/** 52px rows: hover turns the number into ▶; the playing row has an accent title and bars. No ··· at 768px and wider. */
export function TrackRow({ track, number, subtitle, playing, onPlay, menu, lead, rowProps, className = '', alwaysShowMore, trail, clickToPlay, rating }: TrackRowProps) {
  const paused = useAtomValue(pausedAtom)
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  const showKey = useAtomValue(showKeyAtom)
  const showBpm = useAtomValue(showBpmAtom)
  const key = keyText(track, notation)
  const label = keyLabel(track, notation)
  // Screen readers hear the key and BPM in the row's description: the row's own label is the title.
  const description = [showKey && label, showBpm && bpmLabel(track), menu && 'Actions: Shift+F10'].filter(Boolean).join('. ')
  return (
    <div
      role="listitem"
      className={`tr${playing ? ' playing' : ''} ${className}`}
      onDoubleClick={clickToPlay ? undefined : onPlay}
      onClick={clickToPlay ? (e) => { if (!(e.target as HTMLElement).closest('button, a')) onPlay() } : undefined}
      onKeyDown={(e) => {
        if (e.key === 'Enter' && e.target === e.currentTarget) onPlay()
        else if (menu && isMenuKey(e)) {
          e.preventDefault()
          // Anchored at the row: the ··· is hidden on wide screens.
          openMenuAt(menu(), e.currentTarget, e.currentTarget, true)
        }
      }}
      {...(menu ? rowMenuProps(menu) : {})}
      tabIndex={0}
      aria-label={track.title}
      {...(description ? { 'aria-description': description } : {})}
      {...rowProps}
    >
      {lead}
      {number !== undefined ? (
        <span className="n num">
          {playing ? <Bars paused={paused} /> : <span className="idx">{number || ''}</span>}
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
      {/* Wide screens only, when turned on in Settings: an empty cell keeps the column for a track with no value. */}
      {showKey && <HoverTip className={`k num ${notation}`} label={label}><span aria-hidden="true">{key}</span></HoverTip>}
      {showBpm && <span className="bpm num" aria-hidden="true">{bpmText(track)}</span>}
      {rating && <span className="rated" role="img" aria-label={rating === 'Up' ? 'Liked' : 'Disliked'}>
        {rating === 'Up' ? <ThumbUp size={16} filled /> : <ThumbDown size={16} filled />}</span>}
      <span className="d num">{duration(track.durationInSeconds)}</span>
      {trail}
      <button className="ib more" aria-label={`More options for ${track.title}`} style={alwaysShowMore ? { opacity: 1 } : undefined}
        onClick={(e) => menu && openMenuAt(menu(), e.currentTarget, e.currentTarget.closest('.tr'), e.detail === 0)}><More size={18} /></button>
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
