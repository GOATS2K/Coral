import { useEffect, useState } from 'react'

/**
 * True while a sticky element sits stuck at its top. Pass `mark` as the ref of an empty element just before it. The
 * sticky bars are see-through at rest, over the page's wash, and take the ground colour once stuck.
 */
export function useStuck(top: () => number) {
  const [el, mark] = useState<HTMLDivElement | null>(null)
  const [stuck, setStuck] = useState(false)
  useEffect(() => {
    const root = el?.closest('.content')
    if (!el || !root) return
    const io = new IntersectionObserver(([e]) => setStuck(!e.isIntersecting && e.boundingClientRect.top < e.rootBounds!.top + 1),
      { root, rootMargin: `-${top()}px 0px 0px 0px` })
    io.observe(el)
    return () => io.disconnect()
  }, [el, top])
  return { mark, stuck }
}
