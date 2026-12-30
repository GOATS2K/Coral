import { useEffect, useRef, useState } from 'react'

/** Renders a long list 200 rows at a time, adding more as the end scrolls into view. */
export function useWindowed<T>(items: T[], key: unknown, initial = 200) {
  const [state, setState] = useState({ key, n: initial })
  const n = state.key === key ? state.n : 200
  const more = n < items.length
  const sentinel = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const el = sentinel.current
    if (!el || !more) return
    const io = new IntersectionObserver((entries) => {
      if (entries.some((e) => e.isIntersecting)) setState((s) => ({ key, n: (s.key === key ? s.n : 200) + 200 }))
    }, { rootMargin: '800px' })
    io.observe(el)
    return () => io.disconnect()
  }, [key, n, more])
  return { shown: items.slice(0, n), n, sentinel: more ? <div ref={sentinel} style={{ height: 1 }} /> : null }
}

/** A sentinel that calls `more` as it nears the view (800px ahead), for lists the server pages. */
export function useMore(active: boolean, more: () => void, key: unknown) {
  const sentinel = useRef<HTMLDivElement>(null)
  useEffect(() => {
    const el = sentinel.current
    if (!el || !active) return
    const io = new IntersectionObserver((entries) => {
      if (entries.some((e) => e.isIntersecting)) more()
    }, { rootMargin: '800px' })
    io.observe(el)
    return () => io.disconnect()
  }, [active, more, key])
  return active ? <div ref={sentinel} style={{ height: 1 }} /> : null
}
