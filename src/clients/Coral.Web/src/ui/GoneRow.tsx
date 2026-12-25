import type { Schemas } from '../api/client'
import { duration } from '../lib/format'
import { isMenuKey, openMenuAt, rowMenuProps, type MenuSpec } from '../state/menu'
import { showToast } from '../state/toast'
import { NoCover } from './Cover'
import { More } from './icons'
import { HoverTip } from './Tip'

/** A playlist's track that isn't in Coral now. `position` is its place among all rows of the list. */
export type GoneTrack = Schemas['GonePlaylistTrackDto']

/** The greyed row of a track that is gone: it can't play. Hovering says why, and so does a tap or Enter. */
export function GoneRow({ track, menu }: { track: GoneTrack; menu: () => MenuSpec }) {
  const why = track.fileGone ? 'This track’s file is gone.' : 'The music folder this track belongs to is gone.'
  const tell = () => showToast({ text: why })
  return (
    <HoverTip className="gone" label={why}>
      <div role="listitem" className="tr" tabIndex={0} aria-label={track.title} aria-description={`${why} Actions: Shift+F10`} {...rowMenuProps(menu)}
        onClick={(e) => { if ((e.nativeEvent as PointerEvent).pointerType !== 'mouse' && !(e.target as HTMLElement).closest('.more')) tell() }}
        onKeyDown={(e) => {
          if (e.key === 'Enter' && e.target === e.currentTarget) tell()
          else if (isMenuKey(e)) { e.preventDefault(); openMenuAt(menu(), e.currentTarget, e.currentTarget, true) }
        }}>
        <span className="thumb dim"><NoCover className="" decorative /></span>
        <div className="t dim"><b className="ell">{track.title}</b><i className="ell">{track.artist}</i></div>
        <span className="d num dim">{duration(track.durationInSeconds)}</span>
        <button className="ib more" aria-label={`More options for ${track.title}`}
          onClick={(e) => openMenuAt(menu(), e.currentTarget, e.currentTarget.closest('.tr'), e.detail === 0)}><More size={18} /></button>
      </div>
    </HoverTip>
  )
}
