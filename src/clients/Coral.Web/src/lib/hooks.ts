import { useAtomValue } from 'jotai'
import { hashKey, useQuery } from '@tanstack/react-query'
import { useCallback, useEffect, useState, type CSSProperties } from 'react'
import { coral, coverColors, coverVars, type CoverColors } from './color'
import { art } from '../api/client'
import { albumsAtom, currentAtom, isLightAtom } from '../state/atoms'
import { trackArtwork } from './albums'

export type Loadable<T> = { data?: T; error?: string; loading: boolean }

type Key = readonly unknown[]

/**
 * One query from the cache (src/api/queries.ts), as the pages read it: `data` and `error` belong to this key, so
 * another album's data never shows while this one loads. A key seen before shows its data at once and refreshes in
 * the background. `error` shows only with no data. While Try again runs it keeps the last error of this key (React
 * Query clears it when a query with no data fetches again), so the page says "Trying…" under its message.
 * `lastError` is the last fetch's error even with data, for screens with no offline card (first run).
 */
export function useServer<T>(key: Key, load: () => Promise<T>, opts: { enabled?: boolean; refetchInterval?: number | false; staleTime?: number; gcTime?: number } = {}):
  Loadable<T> & { reload: () => void; lastError?: string } {
  const q = useQuery({ queryKey: key, queryFn: async () => (await load()) ?? null, ...opts })
  const k = hashKey(key)
  const message = q.error ? (q.error instanceof Error ? q.error.message : 'Something went wrong.') : undefined
  const [failed, setFailed] = useState<{ key: string; message: string } | null>(null)
  if (message && (failed?.key !== k || failed.message !== message)) setFailed({ key: k, message })
  const data = (q.data ?? undefined) as T | undefined
  const error = q.data !== undefined ? undefined : message ?? (q.isFetching && failed?.key === k ? failed.message : undefined)
  const { refetch } = q
  const reload = useCallback(() => void refetch(), [refetch])
  return { data, error, lastError: message, loading: q.isFetching || (q.isPending && opts.enabled !== false), reload }
}

/** True once `active` has stayed true for `ms`: loading states show only for slow loads. */
export function useDelayed(active: boolean, ms = 300) {
  const [shown, setShown] = useState(false)
  useEffect(() => {
    if (!active) return
    const t = setTimeout(() => setShown(true), ms)
    return () => { clearTimeout(t); setShown(false) }
  }, [active, ms])
  return active && shown
}

/** The colours a cover lights, as CSS variables for a container's style. */
export function useCoverStyle(url: string | undefined): CSSProperties {
  const light = useAtomValue(isLightAtom)
  const [colors, setColors] = useState<CoverColors>(coral)
  useEffect(() => {
    let live = true
    void coverColors(url).then((c) => live && setColors(c))
    return () => { live = false }
  }, [url])
  const vars: CSSProperties = coverVars(colors, light)
  return vars
}

/** The playing cover's colours, lighting the shell (player bar, Home wash, Now playing). */
export function usePlayingStyle(): CSSProperties {
  const current = useAtomValue(currentAtom)
  const albums = useAtomValue(albumsAtom)
  return useCoverStyle(current ? art(trackArtwork(current.track, albums), 'medium') : undefined)
}
