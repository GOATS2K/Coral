import { useState } from 'react'
import { api } from '../api/client'

/** Favourite toggling for the playing track (optimistic). */
export function useFavourite(trackId: string | undefined, initial: boolean) {
  const [state, setState] = useState<{ id?: string; on: boolean }>({ id: trackId, on: initial })
  const on = state.id === trackId ? state.on : initial
  const toggle = async () => {
    if (!trackId) return
    setState({ id: trackId, on: !on })
    try {
      if (on) await api.DELETE('/api/favorites/tracks/{trackId}', { params: { path: { trackId } } })
      else await api.POST('/api/favorites/tracks/{trackId}', { params: { path: { trackId } } })
    } catch (e) {
      console.warn('[favourite] failed', e)
      setState({ id: trackId, on })
    }
  }
  return [on, toggle] as const
}
