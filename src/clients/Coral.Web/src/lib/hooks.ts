import { useAtomValue } from 'jotai'
import { useCallback, useEffect, useState, type CSSProperties } from 'react'
import { coral, coverColors, coverVars, type CoverColors } from './color'
import { art } from '../api/client'
import { albumsAtom, currentAtom, isLightAtom } from '../state/atoms'
import { trackArtwork } from './albums'

export type Loadable<T> = { data?: T; error?: string; loading: boolean }

type Answer<T> = { key: string; tick: number; data?: T; error?: string }

/**
 * Runs an async loader when its key changes; the last answer wins. `data` and `error` belong to the current key
 * (another album's data never shows while this one loads); a reload keeps them while `loading` is true, so a
 * failed page can say "Trying…" under its message.
 */
export function useLoad<T>(load: () => Promise<T>, key: (string | number | boolean | null | undefined)[]): Loadable<T> & { reload: () => void } {
  const [answer, setAnswer] = useState<Answer<T> | null>(null)
  const [tick, setTick] = useState(0)
  const k = JSON.stringify(key)
  useEffect(() => {
    let live = true
    load().then(
      (data) => live && setAnswer({ key: k, tick, data }),
      (e: unknown) => live && setAnswer({ key: k, tick, error: e instanceof Error ? e.message : 'Something went wrong.' }),
    )
    return () => { live = false }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [k, tick])
  const reload = useCallback(() => setTick((t) => t + 1), [])
  const current = answer?.key === k ? answer : null
  return { data: current?.data, error: current?.error, loading: !current || current.tick !== tick, reload }
}

/** True once `active` has stayed true for `ms`: loading states show only for slow loads (Round W6). */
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
  return useCoverStyle(current ? art(trackArtwork(current.track, albums), 'small') : undefined)
}
