import { useCallback, useMemo, useState } from 'react'
import { useQueries } from '@tanstack/react-query'
import { api, get, type Schemas } from '../api/client'
import { keys, queryClient } from '../api/queries'
import { rememberAlbums } from './albums'
import { playThenFill, queueBefore, queueMax, type Run } from './playFromServer'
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
 * page loads when it shows. `view`: the items on screen (null until known). `open`: how many pages a visit had.
 */
export function useMatches<T extends { id: string }>(q: string, type: MatchFilter, view: { first: number; last: number } | null, open: number) {
  const [count, setCount] = useState(() => Math.max(1, cachedPages(q, type, open)))
  const onScreen = (page: number) => !!view && page >= Math.floor(view.first / pageSize) && page <= Math.floor(view.last / pageSize)
  const results = useQueries({
    queries: Array.from({ length: count }, (_, page) => ({
      queryKey: pageKey(q, type, page),
      queryFn: () => loadMatches(q, type, page * pageSize),
      // The last page is the only one that can have no data yet.
      enabled: onScreen(page) || (page === count - 1 && !queryClient.getQueryData(pageKey(q, type, page))),
    })),
  })
  const last = results[count - 1]
  // The latest answer knows the total best: the library can change between two pages.
  const newest = results.reduce((a, b) => (b.data && b.dataUpdatedAt > (a.data ? a.dataUpdatedAt : -1) ? b : a))
  const total = newest.data ? totalOf(newest.data, type) : undefined

  // The rows with their place in the server's list. A match that moved between two answers shows once.
  const version = results.map((r) => r.dataUpdatedAt).join()
  const rows = useMemo(() => {
    const seen = new Set<string>()
    const rows: { item: T; index: number }[] = []
    results.forEach((r, page) => {
      if (!r.data) return
      ;(itemsOf(r.data, type) as unknown as T[]).forEach((item, i) => {
        if (seen.has(item.id)) return
        seen.add(item.id)
        rows.push({ item, index: page * pageSize + i })
      })
    })
    return rows
    // `version` stands for the answers.
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [version, type])

  const more = useCallback(() => setCount((n) => n + 1), [])
  const sentinel = useMore(!!last.data && total !== undefined && count * pageSize < total, more, count)
  return { rows, total, pages: count, sentinel, last }
}

/** The server's tracks from one place to another (not included), 200 an answer. */
async function tracksFrom(q: string, from: number, to: number) {
  const offsets: number[] = []
  for (let at = from; at < to; at += pageSize) offsets.push(at)
  const pages = await Promise.all(offsets.map((at) => loadMatches(q, 'Tracks', at, Math.min(pageSize, to - at))))
  return pages.flatMap((p) => p.tracks)
}

/** The clicked match at once, then up to 100 before it for Previous and 500 from it on. `here`: the loaded ones around it. */
export function playMatches(q: string, index: number, here: Run, total: number) {
  const from = Math.max(0, index - queueBefore)
  const to = Math.min(Math.max(total, here.first + here.tracks.length), index + queueMax)
  const first = Math.max(from, here.first)
  const run = { first, tracks: here.tracks.slice(first - here.first, to - here.first) }
  void playThenFill(run, index, from, to, { kind: 'search', id: q }, (a, b) => tracksFrom(q, a, b), 'Can’t play. Try again.')
}
