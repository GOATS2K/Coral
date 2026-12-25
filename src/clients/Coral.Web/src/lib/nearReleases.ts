import { useCallback, useEffect, useRef, useState } from 'react'

/** How far ahead of the window releases load their tracks, and how far ahead they are drawn. */
const loadAhead = '2400px'
const drawAhead = '1200px'

type Near = { load: Set<string>; draw: Set<string> }

/**
 * Which releases of the list are near the window: within 2,400px they load their tracks, within 1,200px they are
 * drawn. Two observers for the whole list, on the scrolling column (.content). Give `observe` as the ref of each
 * release's section; the section carries the release's id in data-id.
 */
export function useNearReleases() {
  const [near, setNear] = useState<Near>({ load: new Set(), draw: new Set() })
  const observers = useRef<{ load: IntersectionObserver; draw: IntersectionObserver } | null>(null)
  useEffect(() => () => { observers.current?.load.disconnect(); observers.current?.draw.disconnect() }, [])
  const observe = useCallback((el: HTMLElement | null) => {
    if (!el) return
    if (!observers.current) {
      const root = el.closest('.content')
      const make = (which: keyof Near, margin: string) => new IntersectionObserver((entries) => setNear((now) => {
        const next = new Set(now[which])
        for (const e of entries) {
          const id = (e.target as HTMLElement).dataset.id ?? ''
          if (e.isIntersecting) next.add(id)
          else next.delete(id)
        }
        const same = next.size === now[which].size && Array.from(next).every((x) => now[which].has(x))
        return same ? now : { ...now, [which]: next }
      }), { root, rootMargin: `${margin} 0px` })
      observers.current = { load: make('load', loadAhead), draw: make('draw', drawAhead) }
    }
    const { load, draw } = observers.current
    load.observe(el)
    draw.observe(el)
    return () => { load.unobserve(el); draw.unobserve(el) }
  }, [])
  return { ...near, observe }
}
