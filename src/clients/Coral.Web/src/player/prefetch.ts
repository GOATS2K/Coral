import { getDefaultStore } from 'jotai'
import { currentAtom, indexAtom, interludeAtom, queueAtom, repeatAtom, shuffleAtom, streamQualityAtom } from '../state/atoms'
import { streamKey, streamLink } from './stream'
import { upNext } from './upNext'

/**
 * Asks for the stream links of the next 2 entries early, with the same request as playback, so the server has their
 * remux or transcode under way (or done) when they play. The answers aren't kept: a track asks again when it loads.
 *
 * The playing track goes first: nothing is sent for a newly loaded track until its own stream request has returned
 * and it plays (or, loaded paused, until its request has returned). The engine says when with ready() and hold().
 */

const store = getDefaultStore()
/**
 * The entry whose own request has returned and that plays: early requests go only while it is still the current one.
 * A jump or a track change sets the queue's atoms before load() calls hold(), so a flag alone would let the new next
 * tracks go before the new current track's request.
 */
let readyFor: string | null = null
let enabled: () => boolean = () => false
/** The pair asked for last (track and quality). */
let asked = new Set<string>()

/** `isPlayer`: this tab plays the queue (Play on), so its next tracks are the ones that will play. */
export function setupPrefetch(isPlayer: () => boolean) {
  enabled = isPlayer
}

/** A new track is loading: its own request goes first. */
export function hold() {
  readyFor = null
}

/** The current track's request has returned and it plays: ask for the next 2. */
export function ready() {
  readyFor = store.get(currentAtom)?.key ?? null
  run()
}

function run() {
  const current = store.get(currentAtom)
  if (!readyFor || current?.key !== readyFor || !enabled()) return
  const pair = upNext(store.get(queueAtom), store.get(indexAtom), store.get(interludeAtom), store.get(repeatAtom), 2)
  const now = new Set<string>()
  for (const item of pair) {
    // By track and quality: two entries of the same track share one stream on the server.
    const k = streamKey(item.track.id, item.track)
    // Repeat one (or the same track queued again): the current track's link is already there.
    if (now.has(k) || item.track.id === current?.track.id) continue
    now.add(k)
    if (asked.has(k)) continue
    console.info('[prefetch] preparing', item.track.title)
    void streamLink(item.track).catch((e: unknown) => console.info('[prefetch] failed for', item.track.title, e))
  }
  asked = now
}

for (const a of [queueAtom, indexAtom, interludeAtom, repeatAtom, shuffleAtom, streamQualityAtom]) store.sub(a, run)
