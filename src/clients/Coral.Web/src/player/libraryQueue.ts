import { api, get, type Schemas, type Track } from '../api/client'
import { getDefaultStore } from 'jotai'
import { contextAtom, indexAtom, queueAtom, type PlaybackContext } from '../state/atoms'
import * as engine from './engine'

/**
 * The Tracks page's queues: a shuffle of the library from the server, or the list from a row on. The queue starts
 * with the first tracks and then holds up to 500 after the playing one, topped up as they play, so Play on takes
 * about 30 hours along when the queue moves to another device. The library never goes into the queue whole.
 */

export type TrackSort = Schemas['TrackSort']

const context: PlaybackContext = { kind: 'tracks', id: 'tracks' }
/** Tracks after the playing one. */
const ahead = 500
/** Fewer than this ahead: top up. */
const low = 450
const first = 50
const page = 200

type Next = (limit: number) => Promise<Track[]>

interface Source {
  next: Next
  /** The last entry this source added: when it leaves the queue, the queue isn't this source's any more. */
  lastKey: string
}

const store = getDefaultStore()
let source: Source | null = null
/** Counts the starts, so a remote fill stops when another play begins. */
let started = 0
let filling = false

/** Shuffle: the library (no Find text), or exactly the tracks Find shows. A new order each time. */
export async function shuffleTracks(find: string) {
  const q = find.trim() || undefined
  const start = await get(api.GET('/api/tracks/shuffle', { params: { query: { find: q, limit: first } } }))
  if (!start.tracks.length) return
  let cursor = start.tracks[start.tracks.length - 1].id
  let done = start.tracks.length < first
  begin(start.tracks, false, async (limit) => {
    if (done) return []
    const r = await get(api.GET('/api/tracks/shuffle', { params: { query: { seed: start.seed, after: cursor, find: q, limit } } }))
    if (r.tracks.length) cursor = r.tracks[r.tracks.length - 1].id
    done = r.tracks.length < limit
    return r.tracks
  })
}

/**
 * Plays the list from `index` on, in its sort and Find: the loaded rows first, then the next pages from the server.
 * `shuffle`: as playTracks (false for Play, unset for a row click).
 */
export function playTrackList(loaded: Track[], index: number, total: number, sort: TrackSort, find: string, shuffle?: boolean) {
  const tracks = loaded.slice(index, index + first)
  if (!tracks.length) return
  const q = find.trim() || undefined
  let offset = index + tracks.length
  begin(tracks, shuffle, async (limit) => {
    if (offset >= total) return []
    const r = await get(api.GET('/api/tracks/page', { params: { query: { sort, find: q, offset, limit } } }))
    offset += r.tracks.length
    if (!r.tracks.length) total = offset
    return r.tracks
  })
}

function begin(tracks: Track[], shuffle: boolean | undefined, next: Next) {
  source = null
  const run = ++started
  engine.playTracks(tracks, 0, context, shuffle)
  if (!engine.isLocalPlayer()) return void fillRemote(next, run)
  const queue = store.get(queueAtom)
  source = { next, lastKey: queue[queue.length - 1].key }
  void fill()
}

const left = () => store.get(queueAtom).length - 1 - store.get(indexAtom)

/** Tops the queue up to 500 ahead, while this tab plays it. */
async function fill() {
  const s = source
  if (!s || filling || !engine.isLocalPlayer()) return
  if (!store.get(queueAtom).some((i) => i.key === s.lastKey)) {
    source = null
    return
  }
  if (left() >= low) return
  filling = true
  try {
    while (source === s && left() < ahead) {
      const tracks = await s.next(Math.min(page, ahead - left()))
      if (source !== s) return
      if (!tracks.length) {
        source = null
        return
      }
      const keys = engine.addToQueue(tracks)
      if (keys.length) s.lastKey = keys[keys.length - 1]
    }
  } catch (e) {
    // The next track change tries again.
    console.info('Tracks: could not load the next tracks', e)
  } finally {
    filling = false
  }
}

/**
 * Playing on another device: send it the next 450 once, so it has 500 like a queue started here. The Tracks context
 * comes back from the hub some time after the command, so another play there ends this only once that context has
 * been seen and then changed.
 */
async function fillRemote(next: Next, run: number) {
  let seen = store.get(contextAtom)?.kind === 'tracks'
  let replaced = false
  const unsub = store.sub(contextAtom, () => {
    if (store.get(contextAtom)?.kind === 'tracks') seen = true
    else if (seen) replaced = true
  })
  try {
    for (let sent = first; sent < ahead;) {
      const tracks = await next(Math.min(page, ahead - sent))
      if (!tracks.length || run !== started || replaced) return
      engine.addToQueue(tracks)
      sent += tracks.length
    }
  } catch (e) {
    console.info('Tracks: could not send the next tracks', e)
  } finally {
    unsub()
  }
}

store.sub(indexAtom, () => void fill())
