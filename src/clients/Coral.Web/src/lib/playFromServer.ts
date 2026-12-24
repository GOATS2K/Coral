import { getDefaultStore } from 'jotai'
import type { Track } from '../api/client'
import * as engine from '../player/engine'
import { queueAtom, type PlaybackContext } from '../state/atoms'
import { showToast } from '../state/toast'

/** The queue holds at most this many tracks of a long list (Tracks, Search) from the clicked row on. */
export const queueMax = 500
/** And up to this many before the clicked row, for Previous. */
export const queueBefore = 100

let plays = 0
/**
 * Plays what the server answers from `start` (`shuffle` as playTracks). Another play started while it loads wins: a
 * later click here counts up, and any other play replaces the queue's first entry. Then this answer is dropped.
 */
export async function playFromServer(load: () => Promise<Track[]>, start: number, context: PlaybackContext, shuffle: boolean | undefined, failed: string) {
  const n = ++plays
  const store = getDefaultStore()
  const first = () => store.get(queueAtom)[0]?.key
  const before = first()
  const latest = () => n === plays && first() === before
  try {
    const tracks = await load()
    if (latest()) engine.playTracks(tracks, start, context, shuffle)
  } catch (e) {
    console.warn(`[${context.kind}] play`, e)
    if (latest()) showToast({ text: failed })
  }
}
