import { useAtomValue } from 'jotai'
import { useState } from 'react'
import { art } from '../api/client'
import { trackArtists, trackArtwork } from '../lib/albums'
import { plural, totalLength } from '../lib/format'
import { queueMenu } from '../lib/menus'
import * as engine from '../player/engine'
import { albumsAtom, autoplayAtom, currentAtom, indexAtom, interludeAtom, pausedAtom, queueAtom } from '../state/atoms'
import { EmptyLine } from '../ui/States'
import * as I from '../ui/icons'
import { Page } from '../ui/Shell'
import { TrackRow } from '../ui/TrackRow'

/** Queue: a 2×2 mosaic header, Pause / Shuffle / Clear, rows with drag handles always shown (no ⊖ circles). */
export function Queue() {
  const queue = useAtomValue(queueAtom)
  const index = useAtomValue(indexAtom)
  const interlude = useAtomValue(interludeAtom)
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  const paused = useAtomValue(pausedAtom)
  const autoplay = useAtomValue(autoplayAtom)
  const [drag, setDrag] = useState<{ from: number; over: number; after: boolean } | null>(null)

  const covers: string[] = []
  for (const q of queue) {
    const u = art(trackArtwork(q.track, albums), 'small')
    if (u && !covers.includes(u)) covers.push(u)
    if (covers.length === 4) break
  }
  const length = queue.reduce((s, q) => s + q.track.durationInSeconds, 0)
  const playingCover = current ? art(trackArtwork(current.track, albums), 'small') : undefined

  const drop = () => {
    if (!drag) return
    let to = drag.over + (drag.after ? 1 : 0)
    if (drag.from < to) to -= 1
    if (to !== drag.from) engine.moveInQueue(drag.from, to)
    setDrag(null)
  }

  return (
    <Page title="Queue" wash="cover" washHeight={600} coverUrl={playingCover}>
      <div className="hero">
        <div className="art mosaic" aria-hidden="true" style={covers.length < 4 ? { display: 'block' } : undefined}>
          {(covers.length < 4 ? covers.slice(0, 1) : covers).map((u) => <img key={u} src={u} alt="" style={covers.length < 4 ? { width: '100%', height: '100%' } : undefined} />)}
        </div>
        <div className="meta">
          <h1>Queue</h1>
          <span className="details num">{[plural(queue.length, 'track'), totalLength(length)].join(' · ')}</span>
          <div className="buttons">
            <button className="pill accent" disabled={!current} onClick={engine.toggle}>{paused ? <><I.Play />Play</> : <><I.Pause />Pause</>}</button>
            <button className="pill" onClick={() => engine.setShuffle(true)}><I.Shuffle />Shuffle</button>
            <button className="pill text" onClick={engine.clearQueue}>Clear</button>
          </div>
        </div>
      </div>
      <div role="list" className="tracks" onDragOver={(e) => e.preventDefault()} onDrop={drop}>
        {queue.map((q, i) => (
          <TrackRow
            key={q.key}
            track={q.track}
            playing={!interlude && i === index}
            subtitle={trackArtists(q.track)}
            onPlay={() => engine.playIndex(i)}
            alwaysShowMore
            menu={() => queueMenu(q)}
            lead={<span className="handle" aria-hidden="true"><I.Handle size={18} /></span>}
            className={drag?.from === i ? 'dragging' : drag?.over === i ? (drag.after ? 'drop-after' : 'drop-before') : ''}
            rowProps={{
              draggable: true,
              onDragStart: (e) => { e.dataTransfer.effectAllowed = 'move'; setDrag({ from: i, over: i, after: false }) },
              onDragOver: (e) => {
                e.preventDefault()
                const r = e.currentTarget.getBoundingClientRect()
                const after = e.clientY > r.top + r.height / 2
                if (drag && (drag.over !== i || drag.after !== after)) setDrag({ ...drag, over: i, after })
              },
              onDragEnd: () => setDrag(null),
            }}
          />
        ))}
      </div>
      {queue.length > 0 && index + 1 >= queue.length && (
        <EmptyLine>{autoplay ? 'Nothing up next. More like this keeps playing when this track ends.' : 'Nothing up next.'}</EmptyLine>
      )}
    </Page>
  )
}
