import { useState } from 'react'
import { api } from '../api/client'
import * as I from './icons'

type Favourite = { kind: 'album' | 'artist'; id: string; initial: boolean }

/** Play/Pause (accent) and Shuffle (glass) pills, then the 40px heart and ··· circles. */
export function HeroButtons({ playing, onPlay, onShuffle, favourite, extra, playLabel = 'Play', more }: {
  playing: boolean; onPlay: () => void; onShuffle: () => void; favourite?: Favourite; extra?: React.ReactNode; playLabel?: string; more?: boolean
}) {
  const [fav, setFav] = useState<{ id?: string; on: boolean }>({ on: false })
  const on = favourite ? (fav.id === favourite.id ? fav.on : favourite.initial) : false
  const toggleFav = async () => {
    if (!favourite) return
    const { kind, id } = favourite
    setFav({ id, on: !on })
    try {
      if (kind === 'album') {
        if (on) await api.DELETE('/api/favorites/albums/{albumId}', { params: { path: { albumId: id } } })
        else await api.POST('/api/favorites/albums/{albumId}', { params: { path: { albumId: id } } })
      } else if (on) await api.DELETE('/api/favorites/artists/{artistId}', { params: { path: { artistId: id } } })
      else await api.POST('/api/favorites/artists/{artistId}', { params: { path: { artistId: id } } })
    } catch (e) {
      console.warn('[favourite] failed', e)
      setFav({ id, on })
    }
  }
  return (
    <div className="buttons">
      <button className="pill accent" onClick={onPlay}>{playing ? <><I.Pause />Pause</> : <><I.Play />{playLabel}</>}</button>
      <button className="pill" onClick={onShuffle}><I.Shuffle />Shuffle</button>
      {extra}
      {favourite && (
        <button className="ib lg glass" aria-label={on ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={on}
          style={on ? { color: 'var(--accent-text)' } : undefined} onClick={() => void toggleFav()}><I.Heart filled={on} /></button>
      )}
      {(favourite || more) && <button className="ib lg glass" aria-label="More options"><I.More /></button>}
    </div>
  )
}
