import { useEffect, useLayoutEffect, useState, type CSSProperties, type RefObject } from 'react'
import { contentScroller } from './keepPlace'

/** How a list lays out: items in a row, and the height of a row with its gap. 0 until it is measured. */
export type RowMetrics = { columns: number; height: number }

type View = { first: number; last: number }

/** Rows drawn above and below the screen, and how many rows the drawn part moves by. */
const spare = 16, step = 8

/**
 * Draws only the rows near the screen of a list with thousands: `from` to `to` of `count`, with padding in place of the
 * others, so the scroll bar and the place stay. Every row must have the same height. `view`: the items on screen, null
 * until the first look. `before`: the metrics of an earlier visit, so Back has the list's whole height at once.
 */
export function useRowWindow(list: RefObject<HTMLElement | null>, count: number, before?: RowMetrics) {
  const [metrics, setMetrics] = useState<RowMetrics>(before ?? { columns: 1, height: 0 })
  const [view, setView] = useState<View | null>(null)
  const { columns, height } = metrics
  const has = count > 0

  useLayoutEffect(() => {
    const el = list.current
    if (!el || !has) return
    const measure = () => {
      // The row kept for its focus is out of the flow (`place`).
      const rows = Array.from(el.children).filter((r) => (r as HTMLElement).style.position !== 'absolute')
      if (rows.length < 2) return
      const top = (i: number) => rows[i].getBoundingClientRect().top
      let n = 1
      while (n < rows.length && top(n) === top(0)) n++
      if (n === rows.length) return
      // Many rows apart, so a height with a fraction adds no error over thousands of rows.
      const lines = Math.floor((rows.length - 1) / n)
      const height = (top(lines * n) - top(0)) / lines
      setMetrics((m) => m.columns === n && Math.abs(m.height - height) < 0.01 ? m : { columns: n, height })
    }
    // It also measures once now, before the first paint.
    const size = new ResizeObserver(measure)
    size.observe(el)
    return () => size.disconnect()
  }, [list, has])

  useEffect(() => {
    const el = contentScroller()
    if (!el || !has) return
    const look = () => {
      const box = list.current?.getBoundingClientRect()
      if (!box) return
      const at = el.getBoundingClientRect()
      const row = (y: number) => height ? Math.max(0, Math.floor((y - box.top) / height)) : 0
      const next = { first: row(at.top) * columns, last: height ? (row(at.bottom) + 1) * columns - 1 : 0 }
      setView((v) => v?.first === next.first && v.last === next.last ? v : next)
    }
    // After Page has put the scroll in its place.
    const first = requestAnimationFrame(look)
    el.addEventListener('scroll', look, { passive: true })
    const size = new ResizeObserver(look)
    size.observe(el)
    return () => { cancelAnimationFrame(first); el.removeEventListener('scroll', look); size.disconnect() }
  }, [list, has, columns, height])

  const lines = Math.ceil(count / columns)
  const top = Math.max(0, Math.min(lines - 1, Math.floor((view?.first ?? 0) / columns)))
  const bottom = Math.floor((view?.last ?? 0) / columns)
  const start = Math.max(0, Math.floor(top / step) * step - spare)
  const end = Math.min(lines, Math.ceil((bottom + 1) / step) * step + spare)
  // `relative`: what a row kept outside the drawn part is placed in.
  const style: CSSProperties = height ? { position: 'relative', paddingTop: start * height, paddingBottom: (lines - end) * height } : {}
  /** Where an item outside the drawn part goes, out of the flow: its own line, and in a grid its own column. */
  const place = (at: number): CSSProperties => ({
    position: 'absolute', top: Math.floor(at / columns) * height, left: 0, right: 0,
    ...(columns > 1 ? { gridColumn: at % columns + 1 } : {}),
  })
  return { from: start * columns, to: end * columns, style, view, metrics, place }
}
