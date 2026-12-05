import { useRef, useState } from 'react'

/** A 4px bar with a knob on hover. Drag or click to set; arrow keys step. */
export function Slider({ value, max, onChange, label, valueText, className = '', step }: {
  value: number; max: number; onChange: (v: number) => void; label: string; valueText?: string; className?: string; step?: number
}) {
  const ref = useRef<HTMLDivElement>(null)
  const [drag, setDrag] = useState<number | null>(null)
  const shown = drag ?? value
  const pct = max > 0 ? Math.min(100, Math.max(0, (shown / max) * 100)) : 0
  const at = (x: number) => {
    const el = ref.current
    if (!el) return 0
    const r = el.getBoundingClientRect()
    return Math.min(1, Math.max(0, (x - r.left) / r.width)) * max
  }
  return (
    <div
      ref={ref}
      className={`slider ${className}${drag !== null ? ' active' : ''}`}
      role="slider" tabIndex={0} aria-label={label} aria-valuemin={0} aria-valuemax={max} aria-valuenow={Math.round(value)} aria-valuetext={valueText}
      onPointerDown={(e) => { e.currentTarget.setPointerCapture(e.pointerId); setDrag(at(e.clientX)) }}
      onPointerMove={(e) => drag !== null && setDrag(at(e.clientX))}
      onPointerUp={(e) => { if (drag !== null) onChange(at(e.clientX)); setDrag(null) }}
      onPointerCancel={() => setDrag(null)}
      onKeyDown={(e) => {
        const s = step ?? max / 20
        if (e.key === 'ArrowRight' || e.key === 'ArrowUp') { e.preventDefault(); onChange(Math.min(max, value + s)) }
        if (e.key === 'ArrowLeft' || e.key === 'ArrowDown') { e.preventDefault(); onChange(Math.max(0, value - s)) }
      }}
    >
      <div className="rail-bg" />
      <div className="fill" style={{ width: `${pct}%` }} />
      <div className="knob" style={{ left: `${pct}%` }} />
    </div>
  )
}
