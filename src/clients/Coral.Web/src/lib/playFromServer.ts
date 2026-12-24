import { getDefaultStore } from 'jotai'
import type { Track } from '../api/client'
import * as engine from '../player/engine'
import { queueAtom, type PlaybackContext } from '../state/atoms'
import { isRemote } from '../state/remote'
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

/** Loaded tracks of a long list that follow each other, from the first one's place in it. */
export type Run = { first: number; tracks: Track[] }

/**
 * Plays the track at `index` of a long list at once, with the loaded tracks around it. The rest of `from` to `to`
 * joins the queue when it has loaded (`load` gives the tracks from one place to another, not included), and the playing
 * track goes on. Pause, seek and skip don't matter. A play or a queue change by the user does: then the rest is dropped.
 */
export async function playThenFill(here: Run, index: number, from: number, to: number, context: PlaybackContext,
  load: (from: number, to: number) => Promise<Track[]>, failed: string) {
  const end = here.first + here.tracks.length
  const whole = here.first <= from && end >= to
  // Another device takes its queue in one command, so it waits for the whole list.
  if (!whole && isRemote()) return playFromServer(() => load(from, to), index - from, context, undefined, failed)
  const n = ++plays
  engine.playTracks(here.tracks, index - here.first, context)
  if (whole) return
  const store = getDefaultStore()
  // The same entries, also when a shuffle or a drag put them in another order.
  const entries = () => store.get(queueAtom).map((i) => i.key).sort().join()
  const started = entries()
  try {
    const [before, after] = await Promise.all([load(from, here.first), load(end, to)])
    if (n === plays && entries() === started) engine.fillAround(before, after)
  } catch (e) {
    // The track plays on, with the matches that were here.
    console.warn(`[${context.kind}] the rest of the list`, e)
  }
}
