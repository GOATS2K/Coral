import { useLayoutEffect } from 'react'

/** Where a visit to a page was: its scroll position, and what the page needs to draw the same rows (`state`). */
export type Place<T> = { scroll: number; state: T }

/** Per history entry (location.key), so Back and Forward return to the place and a new visit starts at the top. */
const places = new Map<string, Place<unknown>>()

export const placeOf = <T>(entry: string) => places.get(entry) as Place<T> | undefined

/** The element that scrolls the page: the content column. */
export const contentScroller = () => document.querySelector<HTMLElement>('.content')

/** Saves the place of this history entry while the page scrolls. Page's `restoreScroll` sets it again. */
export function useKeepPlace<T>(entry: string, state: T) {
  const key = JSON.stringify(state)
  // A layout effect: its cleanup runs before the next page's rows take over, so their scroll is never saved here.
  useLayoutEffect(() => {
    const el = contentScroller()
    if (!el) return
    const save = () => places.set(entry, { scroll: el.scrollTop, state: JSON.parse(key) as T })
    save()
    el.addEventListener('scroll', save, { passive: true })
    return () => {
      el.removeEventListener('scroll', save)
      // The last scroll's event can still be a frame away.
      save()
    }
  }, [entry, key])
}
