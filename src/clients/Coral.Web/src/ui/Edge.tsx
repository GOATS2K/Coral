import { useAtom, type PrimitiveAtom } from 'jotai'
import { useLayoutEffect, useRef, type KeyboardEvent, type PointerEvent } from 'react'
import { fitYearsAgain } from '../lib/fitYears'

type Limits = { min: number; max: number; normal: number; /** The narrow form's width, for a panel that has one. */ snap?: number }

/** 76 is the sidebar's narrow form: icons with their names under them, as on tablets. */
export const sideLimits: Limits = { min: 200, max: 420, normal: 240, snap: 76 }
export const panelLimits: Limits = { min: 300, max: 560, normal: 360 }

/** The nearest width that is allowed. Under halfway between the narrow form and the minimum, it is the narrow form. */
function fit(width: number, { min, max, snap }: Limits) {
  if (snap && width < (snap + min) / 2) return snap
  return Math.round(Math.min(max, Math.max(min, width)))
}

function step(width: number, by: number, limits: Limits) {
  if (width === limits.snap) return by > 0 ? limits.min : width
  if (width === limits.min && by < 0 && limits.snap) return limits.snap
  return fit(width + by, limits)
}

/**
 * A panel's edge that can be dragged. A double-click puts it back; the arrow keys move it by 16.
 *
 * While it is dragged, the width goes straight to the page and not through React: a new render of the whole page for
 * each movement takes 100 ms with many covers. The atom, which is saved, gets the last one.
 */
export function Edge({ side, atom, limits, label }: { side: 'left' | 'right'; atom: PrimitiveAtom<number>; limits: Limits; label: string }) {
  const [saved, setSaved] = useAtom(atom)
  const width = fit(saved, limits)
  const edge = useRef<HTMLDivElement>(null)
  const drag = useRef<{ x: number; from: number; to: number; frame: number } | null>(null)
  const sign = side === 'left' ? 1 : -1

  const show = (to: number) => {
    const app = edge.current?.parentElement
    app?.style.setProperty(side === 'left' ? '--side-user' : '--np-user', `${to}px`)
    if (limits.snap) app?.toggleAttribute('data-rail', to === limits.snap)
  }
  useLayoutEffect(() => show(width))

  const start = (e: PointerEvent<HTMLDivElement>) => {
    if (e.button) return
    e.preventDefault()
    e.currentTarget.setPointerCapture(e.pointerId)
    drag.current = { x: e.clientX, from: width, to: width, frame: 0 }
    document.body.classList.add('resizing')
  }
  const move = (e: PointerEvent<HTMLDivElement>) => {
    const d = drag.current
    if (!d) return
    d.to = fit(d.from + sign * (e.clientX - d.x), limits)
    d.frame ||= requestAnimationFrame(() => { d.frame = 0; show(d.to) })
  }
  const end = () => {
    const d = drag.current
    if (!d) return
    cancelAnimationFrame(d.frame)
    drag.current = null
    document.body.classList.remove('resizing')
    show(d.to)
    setSaved(d.to)
    fitYearsAgain()
  }
  const key = (e: KeyboardEvent) => {
    const by = e.key === 'ArrowRight' ? 16 * sign : e.key === 'ArrowLeft' ? -16 * sign : 0
    if (!by) return
    e.preventDefault()
    setSaved(step(width, by, limits))
  }

  return (
    <div ref={edge} className={`edge ${side}`} role="separator" aria-orientation="vertical" aria-label={label} tabIndex={0}
      aria-valuemin={limits.snap ?? limits.min} aria-valuemax={limits.max} aria-valuenow={width}
      onPointerDown={start} onPointerMove={move} onLostPointerCapture={end}
      onDoubleClick={() => setSaved(limits.normal)} onKeyDown={key} />
  )
}
