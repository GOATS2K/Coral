import { useAtom, type PrimitiveAtom } from 'jotai'
import { useState } from 'react'

/** The sidebar's narrow form: icons with their names under them, as on tablets. */
export const railWidth = 76
export const sideLimits = { min: 200, max: 420, normal: 240, snap: railWidth }
export const panelLimits = { min: 300, max: 560, normal: 360 }

/**
 * A panel's edge that can be dragged. Smaller than halfway between its minimum and `snap` it takes the narrow form.
 * A double-click puts it back; the arrow keys move it by 16.
 */
export function Edge({ side, atom, limits, label }: { side: 'left' | 'right'; atom: PrimitiveAtom<number>; limits: { min: number; max: number; normal: number; snap?: number }; label: string }) {
  const [width, setWidth] = useAtom(atom)
  const [drag, setDrag] = useState<{ x: number; width: number } | null>(null)
  const fit = (w: number) => limits.snap && w < (limits.snap + limits.min) / 2 ? limits.snap : Math.round(Math.min(limits.max, Math.max(limits.min, w)))
  const sign = side === 'left' ? 1 : -1
  const step = (by: number) => setWidth(limits.snap && width === limits.snap ? (by > 0 ? limits.min : width) : limits.snap && width === limits.min && by < 0 ? limits.snap : fit(width + by))
  return (
    <div className={`edge ${side}${drag ? ' dragging' : ''}`} role="separator" aria-orientation="vertical" aria-label={label} tabIndex={0}
      aria-valuemin={limits.snap ?? limits.min} aria-valuemax={limits.max} aria-valuenow={width}
      onPointerDown={(e) => { if (e.button) return; e.preventDefault(); e.currentTarget.setPointerCapture(e.pointerId); setDrag({ x: e.clientX, width }); document.body.classList.add('resizing') }}
      onPointerMove={(e) => { if (drag) setWidth(fit(drag.width + sign * (e.clientX - drag.x))) }}
      onLostPointerCapture={() => { setDrag(null); document.body.classList.remove('resizing') }}
      onDoubleClick={() => setWidth(limits.normal)}
      onKeyDown={(e) => { if (e.key === 'ArrowRight') step(16 * sign); else if (e.key === 'ArrowLeft') step(-16 * sign); else return; e.preventDefault() }} />
  )
}
