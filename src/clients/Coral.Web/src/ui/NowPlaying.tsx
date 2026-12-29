import { useAtomValue, useSetAtom } from 'jotai'
import { useEffect, useState, useSyncExternalStore } from 'react'
import { Link } from 'react-router'
import { trackArtists } from '../lib/albums'
import { queueMenu, trackMenu } from '../lib/menus'
import * as engine from '../player/engine'
import type { Track } from '../api/client'
import { autoplayAtom, currentAtom, indexAtom, moreLikeThisAtom, moreLikeThisForAtom, nowPlayingOpenAtom, queueAtom, repeatAtom } from '../state/atoms'
import * as I from './icons'
import { TrackRow } from './TrackRow'
import { EmptyLine } from './States'
import { PanelTitles } from './PanelTitles'

/**
 * The 360px Up next panel: no cover, since the player bar shows it and its ··· has the favourite. A header
 * with See all (→ Queue) and ×, the next six tracks, then More like this with ∞. More like this shows 10 rows, then
 * Show more (+10, up to 90).
 */
/** Docked panel with a mouse or pen: rows drag to reorder. Touch keeps press and hold for the menu. */
const dockedQuery = '(min-width: 1100px) and (pointer: fine)'
function useDockedDrag() {
  return useSyncExternalStore((on) => {
    const mq = window.matchMedia(dockedQuery)
    mq.addEventListener('change', on)
    return () => mq.removeEventListener('change', on)
  }, () => window.matchMedia(dockedQuery).matches)
}

type PanelDrag = { from: number | null; rec: Track | null; over: number; after: boolean }

/** The next queued track, below a mix's tracklist. */
export function AfterMix() {
  const index = useAtomValue(indexAtom)
  const next = useAtomValue(queueAtom)[index + 1]
  if (!next) return null
  return (
    <>
      <div className="h2"><h2>After this mix</h2></div>
      <div role="list"><TrackRow track={next.track} playing={false} subtitle={trackArtists(next.track)} onPlay={() => engine.playIndex(index + 1)} menu={() => queueMenu(next)} /></div>
    </>
  )
}

/** Nothing after the playing track. More like this plays only with repeat off, and goes on from the queue's last track. */
export function UpNextEmpty() {
  const last = useAtomValue(queueAtom).at(-1)
  const autoplay = useAtomValue(autoplayAtom)
  const repeat = useAtomValue(repeatAtom)
  return <EmptyLine>{last && autoplay && repeat === 'off' ? `The queue is empty, playing more like ${last.track.title}.` : 'The queue is empty.'}</EmptyLine>
}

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
  // Drag: Up next rows reorder within Up next; a More like this row dropped there is queued at the drop point.
  const draggable = useDockedDrag()
  const [drag, setDrag] = useState<PanelDrag | null>(null)
  const drop = () => {
    if (!drag) return
    const to = index + 1 + drag.over + (drag.after ? 1 : 0)
    if (drag.rec) engine.insertInQueue([drag.rec], to)
    else if (drag.from !== null) {
      const from = index + 1 + drag.from
      const at = from < to ? to - 1 : to
      if (at !== from) engine.moveInQueue(from, at)
    }
    setDrag(null)
  }
  const over = (i: number) => (e: React.DragEvent<HTMLDivElement>) => {
    if (!drag) return
    e.preventDefault()
    e.stopPropagation()
    const r = e.currentTarget.getBoundingClientRect()
    const after = e.clientY > r.top + r.height / 2
    if (drag.over !== i || drag.after !== after) setDrag({ ...drag, over: i, after })
  }
  const dragClass = (i: number) => drag?.from === i && !drag.rec ? 'dragging' : drag?.over === i && upNext.length ? (drag.after ? 'drop-after' : 'drop-before') : ''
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
          <PanelTitles />
          <Link to="/queue">See all</Link>
          <button className="ib" aria-label="Close Up next" onClick={() => setOpen(false)}><I.Close size={18} /></button>
        </div>
        {track ? (
          <>
            <div role="list" className={drag?.rec && !upNext.length ? 'drop-empty' : undefined}
              onDragOver={(e) => { if (drag) { e.preventDefault(); if (!upNext.length && drag.over !== 0) setDrag({ ...drag, over: 0, after: false }) } }} onDrop={drop}>
              {!upNext.length && <UpNextEmpty />}
              {upNext.map((q, i) => (
                <TrackRow key={q.key} track={q.track} playing={false} subtitle={trackArtists(q.track)} onPlay={() => engine.playIndex(index + 1 + i)} menu={() => queueMenu(q)}
                  className={dragClass(i)}
                  rowProps={draggable ? {
                    draggable: true,
                    onDragStart: () => setDrag({ from: i, rec: null, over: i, after: false }),
                    onDragOver: over(i),
                    onDragEnd: () => setDrag(null),
                  } : undefined} />
              ))}
            </div>
            <div className="h2" style={{ alignItems: 'center', marginTop: 16 }}>
              <h2>More like this</h2>
              <button className="ib autoplay" aria-label="Autoplay" aria-pressed={autoplay} onClick={() => engine.setAutoplay(!autoplay)}><I.Autoplay size={18} /></button>
            </div>
            {!recs.length && recsFor === track.id && <EmptyLine>Similar tracks appear here after Coral analyses this track.</EmptyLine>}
            <div role="list">
              {recs.slice(0, n).map((t) => (
                <TrackRow key={t.id} track={t} playing={false} subtitle={trackArtists(t)} onPlay={() => engine.playInterlude(t)} menu={() => trackMenu(t)}
                  rowProps={draggable ? {
                    draggable: true,
                    onDragStart: () => setDrag({ from: null, rec: t, over: upNext.length ? upNext.length - 1 : 0, after: true }),
                    onDragEnd: () => setDrag(null),
                  } : undefined} />
              ))}
            </div>
            {recs.length > n && n < 90 && (
              <button className="link showmore" onClick={() => setShown({ id: track.id, n: n + 10 })}>Show more</button>
            )}
          </>
        ) : null}
      </div>
    </aside>
  )
}
