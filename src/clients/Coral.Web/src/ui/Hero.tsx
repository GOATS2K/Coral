import { useFavouriteOf } from '../lib/favourite'
import { openMenuAt, type MenuSpec } from '../state/menu'
import * as I from './icons'

type Favourite = { kind: 'album' | 'artist'; id: string; initial: boolean }

/** Play/Pause (accent) and Shuffle (glass) pills, then the 40px heart and ··· circles. */
export function HeroButtons({ playing, onPlay, onShuffle, favourite, extra, playLabel = 'Play', menu, disabled }: {
  playing: boolean; onPlay: () => void; onShuffle: () => void; favourite?: Favourite; extra?: React.ReactNode; playLabel?: string
  menu?: () => MenuSpec
  /** Nothing here can play. */
  disabled?: boolean
}) {
  const [on, toggle] = useFavouriteOf(favourite?.kind ?? 'album', favourite?.id, favourite?.initial ?? false)
  return (
    <div className="buttons">
      <button className="pill accent" disabled={disabled} onClick={onPlay}>{playing ? <><I.Pause />Pause</> : <><I.Play />{playLabel}</>}</button>
      <button className="pill" disabled={disabled} onClick={onShuffle}><I.Shuffle />Shuffle</button>
      {extra}
      {favourite && (
        <button className="ib lg glass" aria-label={on ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={on}
          style={on ? { color: 'var(--accent-text)' } : undefined} onClick={() => void toggle()}><I.Heart filled={on} /></button>
      )}
      {menu && <button className="ib lg glass" aria-label="More options" aria-haspopup="menu" onClick={(e) => openMenuAt(menu(), e.currentTarget, null, e.detail === 0)}><I.More /></button>}
    </div>
  )
}
