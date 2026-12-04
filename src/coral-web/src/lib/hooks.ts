import { useAtomValue } from 'jotai'
import { useCallback, useEffect, useState, type CSSProperties } from 'react'
import { coral, coverColors, coverVars, type CoverColors } from './color'
import { art } from '../api/client'
import { albumsAtom, currentAtom, isLightAtom } from '../state/atoms'
import { trackArtwork } from './albums'

export type Loadable<T> = { data?: T; error?: string; loading: boolean }

/** Runs an async loader when its key changes; the last answer wins. */
export function useLoad<T>(load: () => Promise<T>, key: unknown[]): Loadable<T> & { reload: () => void } {
  const [state, setState] = useState<Loadable<T>>({ loading: true })
  const [tick, setTick] = useState(0)
  useEffect(() => {
    let live = true
    load().then(
      (data) => live && setState({ data, loading: false }),
      (e: unknown) => live && setState({ error: e instanceof Error ? e.message : 'Something went wrong.', loading: false }),
    )
    return () => { live = false }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [...key, tick])
  const reload = useCallback(() => setTick((t) => t + 1), [])
  return { ...state, reload }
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
