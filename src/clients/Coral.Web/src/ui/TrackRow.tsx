import { useAtomValue } from 'jotai'
import { useContext, type ReactNode } from 'react'
import { Link } from 'react-router'
import type { Track } from '../api/client'
import { trackArtwork } from '../lib/albums'
import { duration } from '../lib/format'
import { bpmLabel, bpmText, keyLabel, keyText } from '../lib/musicalKey'
import { albumsAtom, keyNotationAtom, pausedAtom, showBpmAtom, showKeyAtom } from '../state/atoms'
import { selectedTracksAtom } from '../state/tagEditor'
import { startTrackDrag } from '../state/trackDrag'
import { clearPick, inPick, PickList, pickClick, pickedOf } from '../lib/picking'
import { selectionMenu } from '../lib/menus'
import { Cover } from './Cover'
import { isMenuKey, openMenuAt, rowMenuProps, type MenuSpec } from '../state/menu'
import { Bars, Handle, More, Play } from './icons'
import { HoverTip } from './Tip'
import { MixColumns } from '../state/mixFilter'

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
  /** A row whose track is not in the library, or a choice in a dialog: it can't go to a playlist. */
  noDrag?: boolean
  /** A row of the user's playlist: dragging it, or Alt+Up and Alt+Down, moves it. */
  reorders?: boolean
}

/** 52px rows: hover turns the number into ▶; the playing row has an accent title and bars. No ··· at 768px and wider. */
export function TrackRow({ track, number, subtitle, playing, onPlay, menu, lead, rowProps, className = '', alwaysShowMore, trail, clickToPlay, noDrag, reorders }: TrackRowProps) {
  const paused = useAtomValue(pausedAtom)
  const albums = useAtomValue(albumsAtom)
  const notation = useAtomValue(keyNotationAtom)
  const mixColumns = useContext(MixColumns)
  const showKey = useAtomValue(showKeyAtom) || mixColumns
  const showBpm = useAtomValue(showBpmAtom) || mixColumns
  // Rows picked with Ctrl/⌘-click and Shift-click (lib/picking)
  const selected = useAtomValue(selectedTracksAtom).includes(track.id)
  const list = useContext(PickList)
  // A right-click on a picked row opens the pick's menu; anywhere else it clears the pick
  const rowMenu = menu && (() => {
    if (list && inPick(track)) return selectionMenu(pickedOf(list))
    clearPick()
    return menu()
  })
  const key = keyText(track, notation)
  const label = keyLabel(track, notation)
  // Screen readers hear the key and BPM in the row's description: the row's own label is the title.
  const description = [showKey && label, showBpm && bpmLabel(track), menu && 'Actions: Shift+F10', reorders && 'Move: Alt+Up or Alt+Down.'].filter(Boolean).join('. ')
  return (
    <div
      role="listitem"
      className={`tr${playing ? ' playing' : ''}${selected ? ' selected' : ''} ${className}`}
      aria-selected={selected || undefined}
      onDoubleClick={clickToPlay ? undefined : (e) => { if (!e.ctrlKey && !e.metaKey && !e.shiftKey) onPlay() }}
      // Shift and Ctrl/⌘ pick rows: no text selection from them
      onMouseDown={(e) => { if (list && (e.shiftKey || e.ctrlKey || e.metaKey)) e.preventDefault() }}
      onClickCapture={(e) => {
        if (list && pickClick(e, track, list)) { e.preventDefault(); e.stopPropagation() }
      }}
      onClick={clickToPlay ? (e) => { if (!(e.target as HTMLElement).closest('button, a')) onPlay() } : undefined}
      onKeyDown={(e) => {
        if (e.key === 'Enter' && e.target === e.currentTarget) onPlay()
        else if (e.key === ' ' && (e.ctrlKey || e.metaKey) && list) {
          e.preventDefault()
          pickClick({ ctrlKey: true, metaKey: false, shiftKey: false }, track, list)
        } else if (rowMenu && isMenuKey(e)) {
          e.preventDefault()
          // Anchored at the row: the ··· is hidden on wide screens.
          openMenuAt(rowMenu(), e.currentTarget, e.currentTarget, true)
        }
      }}
      {...(rowMenu ? rowMenuProps(rowMenu) : {})}
      tabIndex={0}
      aria-label={track.title}
      {...(description ? { 'aria-description': description } : {})}
      draggable={!noDrag && matchMedia('(pointer: fine)').matches}
      {...rowProps}
      onDragStart={noDrag ? undefined : (e) => {
        startTrackDrag(e, list && inPick(track) ? pickedOf(list) : [track], !!rowProps?.onDragStart)
        rowProps?.onDragStart?.(e)
      }}
    >
      {lead}
      {number !== undefined ? (
        <span className="n num">
          {playing ? <Bars paused={paused} /> : <span className={number > 999 ? 'idx wide' : 'idx'}>{number || ''}</span>}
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
      {reorders && <span className="grip" title="Drag to reorder" aria-hidden="true"><Handle size={18} /></span>}
      {/* Wide screens only, when turned on in Settings: an empty cell keeps the column for a track with no value. */}
      {showKey && <HoverTip className={`k num ${notation}`} label={label}><span aria-hidden="true">{key}</span></HoverTip>}
      {showBpm && <span className="bpm num" aria-hidden="true">{bpmText(track)}</span>}
      <span className="d num">{duration(track.durationInSeconds)}</span>
      {trail}
      {menu && <button className="ib more" aria-label={`More options for ${track.title}`} style={alwaysShowMore ? { opacity: 1 } : undefined}
        onClick={(e) => openMenuAt(menu(), e.currentTarget, e.currentTarget.closest('.tr'), e.detail === 0)}><More size={18} /></button>}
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
