import { useAtomValue } from 'jotai'
import { useRef, useState } from 'react'
import { loadedAtom } from '../state/atoms'

/**
 * A 4px bar with a knob on hover. Drag or click to set; arrow keys step. A seek slider sets the value once, when the
 * drag ends. A `live` one (volume) sets it at every move.
 */
export function Slider({ value, max, onChange, label, valueText, className = '', step, live = false, loaded = false, marks, nameAt }: {
  value: number; max: number; onChange: (v: number) => void; label: string; valueText?: string; className?: string; step?: number; live?: boolean
  /** The seek bar: shows the loaded part of the playing track. */
  loaded?: boolean
  /** Small gaps in the bar, where a mix's tunes begin. */
  marks?: number[]
  /** What is there: shown above the bar under the mouse. */
  nameAt?: (v: number) => string
}) {
  const ref = useRef<HTMLDivElement>(null)
  const [drag, setDrag] = useState<number | null>(null)
  const [hover, setHover] = useState<number | null>(null)
  const shown = drag ?? value
  const pct = max > 0 ? Math.min(100, Math.max(0, (shown / max) * 100)) : 0
  const at = (x: number) => {
    const el = ref.current
    if (!el) return 0
    const r = el.getBoundingClientRect()
    return Math.min(1, Math.max(0, (x - r.left) / r.width)) * max
  }
  const follow = (v: number) => {
    setDrag(v)
    if (live) onChange(v)
  }
  return (
    <div
      ref={ref}
      className={`slider ${className}${drag !== null ? ' active' : ''}`}
      role="slider" tabIndex={0} aria-label={label} aria-valuemin={0} aria-valuemax={max} aria-valuenow={Math.round(value)} aria-valuetext={valueText}
      onPointerDown={(e) => { e.currentTarget.setPointerCapture(e.pointerId); follow(at(e.clientX)) }}
      onPointerMove={(e) => { if (drag !== null) follow(at(e.clientX)); if (nameAt && e.pointerType === 'mouse') setHover(at(e.clientX)) }}
      onPointerLeave={() => setHover(null)}
      onPointerUp={(e) => { if (drag !== null && (!live || at(e.clientX) !== drag)) onChange(at(e.clientX)); setDrag(null) }}
      onPointerCancel={() => setDrag(null)}
      onKeyDown={(e) => {
        const s = step ?? max / 20
        if (e.key === 'ArrowRight' || e.key === 'ArrowUp') { e.preventDefault(); onChange(Math.min(max, value + s)) }
        if (e.key === 'ArrowLeft' || e.key === 'ArrowDown') { e.preventDefault(); onChange(Math.max(0, value - s)) }
      }}
    >
      <div className="bar" style={{ maskImage: marks && gaps(marks.map((m) => (100 * m) / max)) }}>
        <div className="rail-bg" />
        {loaded && <LoadedPart length={max} />}
        <div className="fill" style={{ width: `${pct}%` }} />
      </div>
      {nameAt && hover !== null && <span className="slider-tip num" style={{ left: `${(100 * hover) / max}%` }}>{nameAt(hover)}</span>}
      <div className="knob" style={{ left: `${pct}%` }} />
    </div>
  )
}

/** Cuts 2px out of the bar at each of these places (percent), so the page shows through. */
const gaps = (places: number[]) => `linear-gradient(90deg, #000 0${places.filter((p) => p > 0)
  .map((p) => `, #000 calc(${p}% - 1px), transparent 0 calc(${p}% + 1px), #000 0`).join('')}, #000)`

/** Only this redraws while a track loads. A new `id` is a new element, so only growth is animated. */
function LoadedPart({ length }: { length: number }) {
  const part = useAtomValue(loadedAtom)
  if (!part || length <= 0) return null
  return <div key={part.id} className="loaded" aria-hidden="true" style={{ left: `${(100 * part.start) / length}%`, right: `${100 - (100 * part.end) / length}%` }} />
}
