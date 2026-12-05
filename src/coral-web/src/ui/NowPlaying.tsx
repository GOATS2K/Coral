import { useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { art } from '../api/client'
import { trackArtwork, trackArtists } from '../lib/albums'
import { queueMenu, trackMenu } from '../lib/menus'
import { openMenuAt } from '../state/menu'
import * as engine from '../player/engine'
import { albumsAtom, autoplayAtom, currentAtom, indexAtom, moreLikeThisAtom, moreLikeThisForAtom, cantPlayAtom, nowPlayingOpenAtom, queueAtom } from '../state/atoms'
import * as I from './icons'
import { useFavourite } from '../lib/favourite'
import { TrackRow } from './TrackRow'
import { EmptyLine } from './States'
import { CrossfadeCover, TrackSwap } from './TrackChange'

/**
 * The 360px Now playing panel: the full-bleed sleeve, then a glass panel with the title, Up next (4 rows, See all →
 * Queue) and More like this with ∞. More like this shows 10 rows, then Show more (+10, up to 90).
 */
export function NowPlayingPanel({ style }: { style: React.CSSProperties }) {
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  const queue = useAtomValue(queueAtom)
  const index = useAtomValue(indexAtom)
  const recs = useAtomValue(moreLikeThisAtom)
  const recsFor = useAtomValue(moreLikeThisForAtom)
  const cantPlay = useAtomValue(cantPlayAtom)
  const autoplay = useAtomValue(autoplayAtom)
  const setOpen = useSetAtom(nowPlayingOpenAtom)
  const [shown, setShown] = useState({ id: '', n: 10 })
  const track = current?.track
  const [fav, toggleFav] = useFavourite(track?.id, track?.favorited ?? false)
  const n = shown.id === track?.id ? shown.n : 10
  // After an interlude the queue carries on from the entry after the current index.
  const upNext = queue.slice(index + 1, index + 5)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [setOpen])

  return (
    <aside className="np" aria-label="Now playing" style={style}>
      <div className="np-wash" aria-hidden="true" />
      <CrossfadeCover className="sleeve" src={track ? art(trackArtwork(track, albums), 'medium') : undefined} alt={track ? `Cover of ${track.album.name}` : ''} />
      <div className="sleeve-shade" />
      <div className="sleeve-buttons">
        <button className="ib" aria-label="Close Now playing" onClick={() => setOpen(false)}><I.Close /></button>
        <button className="ib" aria-label="More options" aria-haspopup="menu" onClick={(e) => track && openMenuAt(trackMenu(track), e.currentTarget, null, e.detail === 0)}><I.More /></button>
      </div>
      <div className="panel">
        {track ? (
          <>
            <div className="titlerow">
              <TrackSwap id={track.id} style={{ flex: 1, minWidth: 0 }}>
                <h2>{track.title}</h2>
                {cantPlay ? <span className="cant-play">Can’t play this track · skipping</span> : <Link to={`/artists/${track.artists[0]?.id}`}>{trackArtists(track)}</Link>}
              </TrackSwap>
              <button className="ib" aria-label={fav ? 'Remove from favourites' : 'Add to favourites'} aria-pressed={fav}
                style={{ marginRight: -6, color: fav ? 'var(--accent-text)' : undefined }} onClick={() => void toggleFav()}><I.Heart filled={fav} /></button>
            </div>
            <div className="h2"><h2>Up next</h2>{upNext.length > 0 && <Link to="/queue">See all</Link>}</div>
            {!upNext.length && <EmptyLine>{autoplay ? 'Nothing up next. More like this keeps playing when this track ends.' : 'Nothing up next.'}</EmptyLine>}
            <div role="list">
              {upNext.map((q, i) => (
                <TrackRow key={q.key} track={q.track} playing={false} subtitle={trackArtists(q.track)} onPlay={() => engine.playIndex(index + 1 + i)} menu={() => queueMenu(q)} />
              ))}
            </div>
            <div className="h2" id="more-like-this" style={{ alignItems: 'center', marginTop: 16 }}>
              <h2>More like this</h2>
              <button className="ib autoplay" aria-label="Autoplay" aria-pressed={autoplay} onClick={() => engine.setAutoplay(!autoplay)}><I.Autoplay size={18} /></button>
            </div>
            {!recs.length && recsFor === track.id && <EmptyLine>Coral hasn’t analysed how this track sounds yet. Similar tracks show up here once it has.</EmptyLine>}
            <div role="list">
              {recs.slice(0, n).map((t) => (
                <TrackRow key={t.id} track={t} playing={false} subtitle={trackArtists(t)} onPlay={() => engine.playInterlude(t)} menu={() => trackMenu(t)} />
              ))}
            </div>
            {recs.length > n && n < 90 && (
              <button className="pill text showmore" onClick={() => setShown({ id: track.id, n: n + 10 })}>Show more</button>
            )}
          </>
        ) : null}
      </div>
    </aside>
  )
}
