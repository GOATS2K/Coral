import { useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { Link } from 'react-router'
import { trackArtists } from '../lib/albums'
import { queueMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { autoplayAtom, currentAtom, indexAtom, moreLikeThisAtom, moreLikeThisForAtom, nowPlayingOpenAtom, queueAtom } from '../state/atoms'
import * as I from './icons'
import { TrackRow } from './TrackRow'
import { EmptyLine } from './States'

/**
 * The 360px Up next panel (Round W13): no cover, since the player bar shows it and its ··· has the favourite. A header
 * with See all (→ Queue) and ×, the next six tracks, then More like this with ∞. More like this shows 10 rows, then
 * Show more (+10, up to 90).
 */
export function NowPlayingPanel({ style }: { style: React.CSSProperties }) {
  const current = useAtomValue(currentAtom)
  const queue = useAtomValue(queueAtom)
  const index = useAtomValue(indexAtom)
  const recs = useAtomValue(moreLikeThisAtom)
  const recsFor = useAtomValue(moreLikeThisForAtom)
  const autoplay = useAtomValue(autoplayAtom)
  const setOpen = useSetAtom(nowPlayingOpenAtom)
  const [shown, setShown] = useState({ id: '', n: 10 })
  const track = current?.track
  const n = shown.id === track?.id ? shown.n : 10
  // After an interlude the queue carries on from the entry after the current index.
  const upNext = queue.slice(index + 1, index + 7)
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [setOpen])

  return (
    <aside className="np" aria-label="Up next" style={style}>
      <div className="np-wash" aria-hidden="true" />
      <div className="panel">
        <div className="np-head">
          <h2>Up next</h2>
          <Link to="/queue">See all</Link>
          <button className="ib" aria-label="Close Up next" onClick={() => setOpen(false)}><I.Close size={18} /></button>
        </div>
        {track ? (
          <>
            {!upNext.length && <EmptyLine>Nothing up next.</EmptyLine>}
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
