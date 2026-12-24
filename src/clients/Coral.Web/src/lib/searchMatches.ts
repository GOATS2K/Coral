import { useCallback, useEffect, useMemo, useState, type RefObject } from 'react'
import { useQueries } from '@tanstack/react-query'
import { api, get, type Schemas, type Track } from '../api/client'
import { keys, queryClient } from '../api/queries'
import { rememberAlbums } from './albums'
import { contentScroller } from './keepPlace'
import { playFromServer, queueBefore, queueMax } from './playFromServer'
import { useMore } from './windowed'

export type MatchFilter = 'Tracks' | 'Albums' | 'Artists'
type Result = Schemas['SearchResult']

/** The most the server gives in one answer. */
const pageSize = 200

async function loadMatches(q: string, type: MatchFilter, offset: number, limit = pageSize) {
  const { data } = await get(api.GET('/api/search', { params: { query: { query: q, type, offset, limit } } }))
  rememberAlbums([...data.albums, ...data.tracks.map((t) => t.album)])
  return data
}

const pageKey = (q: string, type: MatchFilter, page: number) => [...keys.search(q, type), page] as const

/** How many of a list's first pages the cache still has. */
function cachedPages(q: string, type: MatchFilter, max: number) {
  let n = 0
  while (n < max && queryClient.getQueryData(pageKey(q, type, n))) n++
  return n
}

const itemsOf = (r: Result, type: MatchFilter) => type === 'Tracks' ? r.tracks : type === 'Albums' ? r.albums : r.artists
const totalOf = (r: Result, type: MatchFilter) => type === 'Tracks' ? r.totalTracks : type === 'Albums' ? r.totalAlbums : r.totalArtists

/**
 * One filter's matches, 200 at a time as the list scrolls. Every page is its own query and only the pages on screen are
 * enabled: Back draws the cached pages at once and loads only what shows again, and after a library change each old
 * page loads when it shows. `list` is the element whose children are the rows. `open`: how many pages a visit had.
 */
export function useMatches<T extends { id: string }>(q: string, type: MatchFilter, list: RefObject<HTMLElement | null>, open: number) {
  const [count, setCount] = useState(() => Math.max(1, cachedPages(q, type, open)))
  // Null until the first look, so a page that isn't on screen never loads on Back.
  const [shown, setShown] = useState<{ from: number; to: number } | null>(null)
  const results = useQueries({
    queries: Array.from({ length: count }, (_, page) => ({
      queryKey: pageKey(q, type, page),
      queryFn: () => loadMatches(q, type, page * pageSize),
      // The last page is the only one that can have no data yet.
      enabled: (!!shown && page >= shown.from && page <= shown.to) || (page === count - 1 && !queryClient.getQueryData(pageKey(q, type, page))),
    })),
  })
  const last = results[count - 1]
  // The latest answer knows the total best: the library can change between two pages.
  const newest = results.reduce((a, b) => (b.data && b.dataUpdatedAt > (a.data ? a.dataUpdatedAt : -1) ? b : a))
  const total = newest.data ? totalOf(newest.data, type) : undefined

  // The rows with their place in the server's list. A match that moved between two answers shows once.
  const version = results.map((r) => r.dataUpdatedAt).join()
  const { rows, starts } = useMemo(() => {
    const seen = new Set<string>()
    const rows: { item: T; index: number }[] = []
    const starts: number[] = []
    results.forEach((r, page) => {
      starts.push(rows.length)
      if (!r.data) return
      ;(itemsOf(r.data, type) as unknown as T[]).forEach((item, i) => {
        if (seen.has(item.id)) return
        seen.add(item.id)
        rows.push({ item, index: page * pageSize + i })
      })
    })
    return { rows, starts }
    // `version` stands for the answers.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [version, type])

  // Which pages are on screen: the last page that starts above the top edge, to the last above the bottom edge.
  useEffect(() => {
    const el = contentScroller()
    if (!el) return
    let frame = 0
    const look = () => {
      frame = 0
      const at = el.getBoundingClientRect()
      const pageAt = (y: number) => {
        let low = 0, high = starts.length - 1
        while (low < high) {
          const mid = (low + high + 1) >> 1
          const row = list.current?.children[starts[mid]]
          if (row && row.getBoundingClientRect().top <= y) low = mid
          else high = mid - 1
        }
        return low
      }
      const from = pageAt(at.top), to = pageAt(at.bottom)
      setShown((s) => s?.from === from && s.to === to ? s : { from, to })
    }
    const later = () => { frame ||= requestAnimationFrame(look) }
    later()
    el.addEventListener('scroll', later, { passive: true })
    return () => { el.removeEventListener('scroll', later); cancelAnimationFrame(frame) }
  }, [starts, list])

  const more = useCallback(() => setCount((n) => n + 1), [])
  const sentinel = useMore(!!last.data && total !== undefined && count * pageSize < total, more, count)
  return { rows, total, pages: count, sentinel, last }
}

/**
 * The clicked match and the next 500, and up to 100 before it for Previous. `loaded` is the start of the server's list:
 * when it has them all they play at once, else they load (200 an answer, together).
 */
export function playMatches(q: string, index: number, loaded: Track[], total: number) {
  const from = Math.max(0, index - queueBefore)
  const to = Math.min(total, index + queueMax)
  const load = async () => {
    if (loaded.length >= to) return loaded.slice(from, to)
    const offsets: number[] = []
    for (let at = from; at < to; at += pageSize) offsets.push(at)
    const pages = await Promise.all(offsets.map((at) => loadMatches(q, 'Tracks', at, Math.min(pageSize, to - at))))
    return pages.flatMap((p) => p.tracks)
  }
  void playFromServer(load, index - from, { kind: 'search', id: q }, undefined, 'Can’t play. Try again.')
}
