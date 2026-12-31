import Hls from 'hls.js'
import { getDefaultStore } from 'jotai'
import { api, APIError, get, type Track } from '../api/client'
import { playLogged } from '../api/queries'
import {
  autoplayAtom, bufferingAtom, contextAtom, currentAtom, durationAtom, indexAtom, interludeAtom, loadedAtom,
  cantPlayAtom, moreLikeThisAtom, moreLikeThisForAtom, pausedAtom, playerErrorAtom, positionAtom, queueAtom, repeatAtom, savedVolumeAtom, shuffleAtom, volumeAtom,
  type PlaybackContext, type QueueItem, streamQualityAtom,
} from '../state/atoms'
import { isRemote, sendCommand } from '../state/remote'
import { contextDto } from '../remote/context'
import { uuid } from '../lib/uuid'
import { mediaSessionState, setupMediaSession, sync as syncMediaSession, updatePosition } from './mediaSession'
import { Gapless } from './gapless'
import { ListenedTime } from './listened'
import { Plays } from './plays'
import * as prefetch from './prefetch'
import { sharedToken } from './shared'
import { parsePlaylist, segmentAt } from './playlist'
import { gaplessMime, mse, qualityFor, streamKey, streamLink, wantsGapless, type Stream } from './stream'
import { arrange, matchEntries, movesBetween, type PlaylistEntry } from './playlistOrder'
import { upNext } from './upNext'
import { skipTo } from '../state/tracklist'

/**
 * The one audio element and everything that drives it. Components read the player atoms and call these functions.
 *
 * Streams come from GET /api/stream/tracks/{id} (the agreed delivery API, see stream.ts): HLS in fMP4, or MPEG-TS
 * for MP3 sources (Chrome's MSE rejects MP3 in fMP4). Lossless tracks play gapless (gapless.ts): a run of them shares
 * one MediaSource. Other tracks play with hls.js where Media Source Extensions exist; elsewhere (older iOS Safari) the
 * browser's own HLS does. prefetch.ts asks for the next 2 tracks' streams early.
 */

// Vite's dev server: a hot update runs this module again with a second audio element, and the old one keeps playing.
// Load the whole page again in its place.
if (import.meta.hot) import.meta.hot.accept(() => location.reload())

const store = getDefaultStore()
const audio = new Audio()
audio.preload = 'auto'
let hls: Hls | null = null
let gapless: Gapless | null = null
let loadToken = 0
/** The load whose stream request has returned (the early requests for the next tracks wait for it). */
let linkedToken = -1
/** New links in a row for the current track after its stream was gone (404). */
let relinks = 0

/**
 * Play history: each play of a track gets its own id and reports how long it was heard (plays.ts). Only this tab
 * plays audio when it is the player, so a mirror never reports.
 */
const plays = new Plays({
  log: (id, trackId, from) => sharedToken ? Promise.resolve() : api.POST('/api/history/plays', {
    body: { id, trackId, playlistId: from?.playlistId ?? null, seedTrackId: from?.seedTrackId ?? null, seedPlaylistId: from?.seedPlaylistId ?? null },
  }).then(playLogged),
  // keepalive: the report at a track change or on close outlives the page.
  report: (id, listenedSeconds) => sharedToken ? Promise.resolve() : api.PUT('/api/history/plays/{id}', { params: { path: { id } }, body: { listenedSeconds }, keepalive: true }),
}, uuid)
/** The entry whose start logs a new play when its audio plays (null: part-way in, or one is open). */
let startsPlay: string | null = null
/** The current play ends; the entry's next start (Play again, repeat one) is a new play. */
function endPlay(again: boolean) {
  // Up to the element's time now: timeupdate reports only 4 times a second.
  plays.heard(audio.currentTime)
  startsPlay = again ? store.get(currentAtom)?.key ?? null : null
  return plays.end()
}
function startPlay(item: QueueItem, time?: ListenedTime) {
  startsPlay = null
  plays.start(item.track.id, item, item.track.durationInSeconds, time)
}
/** Sign-out: the play reports while the session is still valid. Waits for it at most 1 s. */
export const finishPlay = () => Promise.race([endPlay(false), new Promise<void>((done) => setTimeout(done, 1000))])

const nativeHls = audio.canPlayType('application/vnd.apple.mpegurl') !== ''

/** Where the loading track is to start, until its audio is there: the bar stays on it. */
let startsAt: number | null = null
/** A load is getting its stream ready. A seek then only moves `startsAt` (Play on sends PlayTracks and Seek at once). */
let linking = false
/** Without gapless: where the stream begins in the track, and up to which time of the stream the server has made audio. */
let streamStart = 0
let madeTo = Infinity

/** The heard track's position: where it is to start until it plays, then the element's time as time of the track. */
const position = () => startsAt ?? (gapless ? gapless.position() : streamStart + audio.currentTime)

let loadedParts = 0
/** The loaded part of the track, for the seek bar. After a seek to a place with no audio yet, the last one stays. */
function updateLoaded() {
  /** From the element's time to time of the track. */
  const shift = gapless ? -gapless.offset() : streamStart
  const at = position() - shift
  const length = store.get(durationAtom)
  const { buffered } = audio
  for (let i = 0; i < buffered.length; i++) {
    // The audio can begin or end a little beside the position.
    if (at < buffered.start(i) - 1 || at > buffered.end(i) + 1) continue
    const start = Math.max(0, buffered.start(i) + shift)
    let end = Math.min(length, buffered.end(i) + shift)
    // The library's length is in whole seconds: the audio can end just before it.
    if (end > length - 1) end = length
    const old = store.get(loadedAtom)
    if (old && start === old.start && end === old.end) return
    // Gapless playback removes played audio, so the start of the same part can move forward.
    const same = old && start > old.start - 0.1 && start <= old.end && end > old.end - 0.1
    store.set(loadedAtom, { id: same ? old.id : ++loadedParts, start, end })
    return
  }
}

/**
 * Plays from `seconds`. The stream has no audio before its start, and none past what the server has made (the browser
 * would go to its end): there the track loads again at that time. True then; `playing`: it starts when it has loaded.
 */
function seekTo(seconds: number, playing = !audio.paused) {
  if (startsAt !== null) startsAt = seconds
  if (linking) return true
  if (gapless) gapless.seek(seconds)
  else if (seconds < streamStart || seconds - streamStart >= madeTo || (hls && startsAt !== null)) {
    void load(playing, seconds, true)
    return true
  } else audio.currentTime = seconds - streamStart
  return false
}

/**
 * A queue entry. Its key is the hub's itemId, so it's a UUID. For play logging it remembers the playlist it came from
 * and the recommendation: the track it was recommended from (More like this, autoplay, a radio's seed) or the
 * playlist it was suggested for.
 */
export const item = (track: Track, auto = false, seedTrackId: string | null = null, seedPlaylistId: string | null = null): QueueItem => {
  const ctx = store.get(contextAtom)
  return { key: uuid(), track, auto, playlistId: ctx?.kind === 'playlist' ? ctx.id : null, seedTrackId, seedPlaylistId }
}

const addedItem = (track: Track): QueueItem => ({ ...item(track), added: true })

/**
 * Play on: this tab is the player. It plays audio and reports to the hub; every other tab and device mirrors it.
 * Playing anything here claims it; the hub hears through onClaim (to tell the other tabs and the server).
 */
let localPlayer = false
let onClaim: (() => void) | null = null
export const isLocalPlayer = () => localPlayer
export function setClaimListener(f: typeof onClaim) { onClaim = f }
function claim() {
  if (localPlayer) return
  localPlayer = true
  syncMediaSession()
  onClaim?.()
}
/**
 * Play on: become the player with this queue, entry and position (TakeOver, or Play here after the player went
 * offline). The hub has already set shuffle, repeat, autoplay, volume and the context.
 */
export function takeOver(queue: QueueItem[], index: number, interlude: QueueItem | null, at: number, play: boolean, order: string[] | null) {
  claim()
  unshuffled = order
  store.set(queueAtom, queue)
  store.set(indexAtom, index)
  store.set(interludeAtom, interlude)
  // Picked up paused: the mirrored state may say playing, and audio that never played fires no pause event.
  if (!play) store.set(pausedAtom, true)
  void load(play, at)
}

/** The browser refused to start audio (no click on this page yet): the hub declines a TakeOver with it. */
let onPlayRejected: (() => void) | null = null
export function setPlayRejectedListener(f: typeof onPlayRejected) { onPlayRejected = f }

/** The audio started playing; the hub reports a TakeOver's first state then. */
let onStarted: (() => void) | null = null
export function setStartedListener(f: typeof onStarted) { onStarted = f }

/** Another tab or device took over (Stop): stop the audio and leave the queue to the mirror. */
export function release() {
  localPlayer = false
  stop()
  syncMediaSession()
}

/** The queue's order before shuffling (item keys), reported to the hub; null while shuffle is off. */
let unshuffled: string[] | null = null
export const unshuffledOrder = () => unshuffled

function shuffled<T>(a: T[]) {
  const b = [...a]
  for (let i = b.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [b[i], b[j]] = [b[j], b[i]]
  }
  return b
}

// MARK: commands

/**
 * Replaces the queue and starts it. With shuffle on, the start track leads and the rest is shuffled.
 * `seedPlaylistId`: the tracks are suggestions for that playlist. `at`: where the first one starts, in seconds.
 */
export function playTracks(tracks: Track[], start = 0, context: PlaybackContext | null = null, shuffle?: boolean, seedPlaylistId: string | null = null, at = 0) {
  if (!tracks.length) return
  if (isRemote()) {
    if (shuffle !== undefined) sendCommand({ kind: 'SetShuffle', on: shuffle })
    sendCommand({ kind: 'PlayTracks', trackIds: tracks.map((t) => t.id), startIndex: start, context: contextDto(context) },
      () => playTracks(tracks, start, context, shuffle, seedPlaylistId, at))
    if (at) sendCommand({ kind: 'Seek', positionMs: Math.round(at * 1000) })
    return
  }
  claim()
  if (shuffle !== undefined) store.set(shuffleAtom, shuffle)
  store.set(contextAtom, context)
  // A radio's tracks were recommended from its seed (the first track is the seed itself)
  const radioSeed = (t: Track) => (context?.kind === 'radio' && context.id !== t.id ? context.id : null)
  let items = tracks.map((t) => item(t, false, radioSeed(t), seedPlaylistId))
  unshuffled = null
  let index = Math.max(0, Math.min(start, items.length - 1))
  if (store.get(shuffleAtom)) {
    const first = shuffle && start === 0 ? items[Math.floor(Math.random() * items.length)] : items[index]
    unshuffled = items.map((i) => i.key)
    items = [first, ...shuffled(items.filter((i) => i !== first))]
    index = 0
  }
  store.set(queueAtom, items)
  store.set(indexAtom, index)
  store.set(interludeAtom, null)
  void load(true, at)
  // From a tune of a mix it is a play of the mix like any other
  if (at) startsPlay = store.get(currentAtom)?.key ?? null
}

/**
 * The rest of a long list joins the queue that has started: before and after it, or among the tracks to come with
 * shuffle on. The playing track goes on.
 */
export function fillAround(before: Track[], after: Track[]) {
  const queue = store.get(queueAtom)
  const index = store.get(indexAtom)
  if (isRemote() || index < 0 || before.length + after.length === 0) return
  const first = before.map((t) => item(t))
  const last = after.map((t) => item(t))
  if (store.get(shuffleAtom)) {
    unshuffled = [...first.map((i) => i.key), ...(unshuffled ?? queue.map((i) => i.key)), ...last.map((i) => i.key)]
    store.set(queueAtom, [...queue.slice(0, index + 1), ...shuffled([...queue.slice(index + 1), ...first, ...last])])
    return
  }
  store.set(queueAtom, [...first, ...queue, ...last])
  store.set(indexAtom, index + first.length)
}

/** More like this: plays now, never joins the queue. */
export function playInterlude(track: Track) {
  if (isRemote()) return sendCommand({ kind: 'PlayInterlude', trackIds: [track.id] }, () => playInterlude(track))
  claim()
  // Recommended from the track More like this was loaded for (the one playing when it was clicked).
  store.set(interludeAtom, item(track, false, store.get(moreLikeThisForAtom) ?? store.get(currentAtom)?.track.id ?? null))
  void load(true)
}

export function playIndex(index: number) {
  if (isRemote()) {
    const key = store.get(queueAtom)[index]?.key
    return key ? sendCommand({ kind: 'JumpTo', itemId: key }, () => playIndex(index)) : undefined
  }
  claim()
  store.set(interludeAtom, null)
  store.set(indexAtom, index)
  void load(true)
}

/** Starts or resumes; nothing if it's already playing. */
export function play() {
  if (!store.get(currentAtom)) return
  if (isRemote()) return sendCommand({ kind: 'Play' }, play)
  // Not the player yet (the queue came from a device that went offline): resume it here, where it left off.
  if (!localPlayer) {
    claim()
    return void load(true, store.get(positionAtom))
  }
  if (!audio.paused) return
  // Its stream is on the way: the same play, and now it starts when it's there (a tune picked in a paused mix)
  if (linking) void load(true, startsAt ?? 0, true)
  else if (!audio.src && !hls) void load(true, startsAt ?? 0)
  else void audio.play().catch(onPlayError)
}

/** Pauses; nothing if it's already paused. */
export function pause() {
  if (!store.get(currentAtom)) return
  if (isRemote()) return sendCommand({ kind: 'Pause' })
  if (localPlayer && !audio.paused) audio.pause()
}

export function toggle() {
  if (!store.get(currentAtom)) return
  if (isRemote()) return store.get(pausedAtom) ? play() : pause()
  // Not the player yet: resume here, even if the mirrored state says playing.
  if (!localPlayer || audio.paused) play()
  else pause()
}

/** In a mix, Next and Previous go from tune to tune. Not in one that can't play: there the queue moves on. */
const tuneStart = (step: 1 | -1) => store.get(cantPlayAtom) ? null : skipTo(store.get(positionAtom), step)

export function next(auto = false) {
  const tune = auto ? null : tuneStart(1)
  if (tune !== null) return seek(tune)
  if (isRemote()) return sendCommand({ kind: 'Next' })
  const queue = store.get(queueAtom)
  const index = store.get(indexAtom)
  if (store.get(interludeAtom)) {
    store.set(interludeAtom, null)
    if (index + 1 < queue.length) return playIndex(index + 1)
  }
  if (auto && store.get(repeatAtom) === 'one') {
    void endPlay(true)
    if (!seekTo(0, true)) void audio.play().catch(onPlayError)
    return
  }
  if (index + 1 < queue.length) return playIndex(index + 1)
  if (store.get(repeatAtom) === 'all' && queue.length) return playIndex(0)
  if (store.get(autoplayAtom)) return continueWithAutoplay()
  if (auto) {
    audio.pause()
    void endPlay(true)
    seekTo(0, false)
  }
}

/**
 * Previous restarts the track only once it has really played 3 s since it started (or was last restarted);
 * otherwise it goes back. Counted from timeupdate steps, so a seek or a late report from the track before doesn't count.
 */
let played = 0
let lastTime: number | null = null
function resetPlayed() { played = 0; lastTime = null }

export function previous() {
  const tune = tuneStart(-1)
  if (tune !== null) return seek(tune)
  if (isRemote()) return sendCommand({ kind: 'Previous' })
  if (played >= 3 || store.get(indexAtom) <= 0) {
    seekTo(0)
    resetPlayed()
    return
  }
  playIndex(store.get(indexAtom) - 1)
}

export function seek(seconds: number) {
  if (isRemote()) {
    store.set(positionAtom, seconds)
    return sendCommand({ kind: 'Seek', positionMs: Math.round(seconds * 1000) })
  }
  seekTo(seconds)
  store.set(positionAtom, seconds)
  updatePosition()
}

/**
 * Play on: a dragged slider changes the volume at every move. The playing device gets at most one SetVolume per
 * 150 ms, and always the last value.
 */
const volumeSendGap = 150
let volumeTimer = 0
let volumeSentAt = -Infinity
let volumeToSend: number | null = null
function sendVolume(v: number) {
  volumeToSend = v
  if (volumeTimer) return
  const send = () => {
    volumeTimer = 0
    if (volumeToSend === null) return
    volumeSentAt = performance.now()
    sendCommand({ kind: 'SetVolume', volume: volumeToSend })
    volumeToSend = null
  }
  const wait = volumeSentAt + volumeSendGap - performance.now()
  if (wait <= 0) send()
  else volumeTimer = window.setTimeout(send, wait)
}
/**
 * Play on: a change on this slider holds it for 1 s after the last change. Reports that arrive in that time don't
 * move it (they may be from before the command landed). When the hold ends, the hub shows the latest report.
 */
let volumeHold = 0
let onVolumeHoldEnd: (() => void) | null = null
export const volumeHeld = () => volumeHold !== 0
export function setVolumeHoldEndListener(f: typeof onVolumeHoldEnd) { onVolumeHoldEnd = f }
/** Leaving remote mode (take over, sign-out): the hold ends with nothing to show. */
export function endVolumeHold() {
  window.clearTimeout(volumeHold)
  volumeHold = 0
  window.clearTimeout(volumeTimer)
  volumeTimer = 0
  volumeToSend = null
}

export function setVolume(v: number) {
  if (isRemote()) {
    store.set(volumeAtom, v)
    sendVolume(v)
    window.clearTimeout(volumeHold)
    volumeHold = window.setTimeout(() => {
      volumeHold = 0
      onVolumeHoldEnd?.()
    }, 1000)
    return
  }
  store.set(savedVolumeAtom, v)
  store.set(volumeAtom, null)
  audio.volume = v
}

export function setShuffle(on: boolean) {
  if (isRemote()) return sendCommand({ kind: 'SetShuffle', on })
  store.set(shuffleAtom, on)
  const queue = store.get(queueAtom)
  const index = store.get(indexAtom)
  if (on && index >= 0) {
    unshuffled = queue.map((i) => i.key)
    store.set(queueAtom, [...queue.slice(0, index + 1), ...shuffled(queue.slice(index + 1))])
  } else if (!on && unshuffled) {
    // Back to the order before shuffling, for what's still to come; entries added since go last.
    const order = new Map(unshuffled.map((k, i) => [k, i]))
    const rest = queue.slice(index + 1).sort((a, b) => (order.get(a.key) ?? 1e9) - (order.get(b.key) ?? 1e9))
    store.set(queueAtom, [...queue.slice(0, index + 1), ...rest])
    unshuffled = null
  }
}

export function setAutoplay(on: boolean) {
  if (isRemote()) return sendCommand({ kind: 'SetAutoplay', on })
  store.set(autoplayAtom, on)
}

export function cycleRepeat() {
  const r = store.get(repeatAtom)
  const to = r === 'off' ? 'all' : r === 'all' ? 'one' : 'off'
  if (isRemote()) return sendCommand({ kind: 'SetRepeat', repeat: to === 'off' ? 'Off' : to === 'all' ? 'All' : 'One' })
  store.set(repeatAtom, to)
}

/** Removes a queue entry; removing the playing one moves on to the next. */
export function removeFromQueue(key: string) {
  if (isRemote()) return sendCommand({ kind: 'Remove', itemIds: [key] })
  const queue = store.get(queueAtom)
  const at = queue.findIndex((i) => i.key === key)
  if (at < 0) return
  const index = store.get(indexAtom)
  store.set(queueAtom, queue.filter((i) => i.key !== key))
  if (at < index) store.set(indexAtom, index - 1)
  else if (at === index && !store.get(interludeAtom)) {
    if (at < queue.length - 1) void load(!audio.paused)
    else {
      store.set(indexAtom, at - 1)
      stop()
    }
  }
}

/** Moves a queue entry from one position to another, keeping the playing entry playing. */
export function moveInQueue(from: number, to: number) {
  const queue = [...store.get(queueAtom)]
  const playing = queue[store.get(indexAtom)]
  const [moved] = queue.splice(from, 1)
  queue.splice(to, 0, moved)
  if (isRemote()) return sendCommand({ kind: 'Move', itemId: moved.key, afterItemId: queue[to - 1]?.key ?? null })
  store.set(queueAtom, queue)
  store.set(indexAtom, queue.indexOf(playing))
}

/**
 * The playlist was reordered from `before` to `after`: its tracks in the queue take the new order, and the playing track
 * goes on. With shuffle on only the order for "shuffle off" changes; Play on has no command for that, so there it stays.
 */
export function followPlaylist(playlistId: string, before: PlaylistEntry[], after: PlaylistEntry[]) {
  const queue = store.get(queueAtom)
  if (!queue.some((i) => i.playlistId === playlistId)) return
  const playing = queue[store.get(indexAtom)]?.key
  if (isRemote()) {
    if (store.get(shuffleAtom)) return
    // Without the player's own autoplay track, which it lines up again
    const mine = queue.filter((i) => !i.auto || i.key === playing)
    const items = arrange(matchEntries(mine, playlistId, before), playing, after)
    for (const m of movesBetween(mine.map((i) => i.key), items.map((i) => i.key))) sendCommand({ kind: 'Move', itemId: m.key, afterItemId: m.after })
    // At once here too: a second move counts from this order
    store.set(queueAtom, [...items, ...queue.filter((i) => !mine.includes(i))])
    store.set(indexAtom, items.findIndex((i) => i.key === playing))
    return
  }
  const byKey = new Map(queue.map((i) => [i.key, i]))
  const items = arrange(matchEntries(unshuffled?.flatMap((k) => byKey.get(k) ?? []) ?? queue, playlistId, before), playing, after)
  if (unshuffled) {
    unshuffled = items.map((i) => i.key)
    for (const i of items) byKey.set(i.key, i)
    store.set(queueAtom, queue.map((i) => byKey.get(i.key)!)) // also sends other devices the new order
    return
  }
  store.set(queueAtom, items)
  store.set(indexAtom, items.findIndex((i) => i.key === playing))
}

/**
 * Puts tracks into the queue at a position (a More like this row dropped into Up next). Play on has no insert-at
 * command, so a remote queue gets Play next for the first slot and Add to queue otherwise.
 */
export function insertInQueue(tracks: Track[], at: number) {
  if (isRemote()) return void sendCommand({ kind: at <= store.get(indexAtom) + 1 ? 'PlayNext' : 'AddToQueue', trackIds: tracks.map((t) => t.id) })
  const queue = store.get(queueAtom)
  if (!queue.length) return playTracks(tracks)
  const index = store.get(indexAtom)
  const items = tracks.map(addedItem)
  store.set(queueAtom, [...queue.slice(0, at), ...items, ...queue.slice(at)])
  if (at <= index) store.set(indexAtom, index + items.length)
}

/** Clear: everything but what's playing. */
export function clearQueue() {
  if (isRemote()) {
    const keep = store.get(queueAtom)[store.get(indexAtom)]?.key
    return sendCommand({ kind: 'Remove', itemIds: store.get(queueAtom).map((i) => i.key).filter((k) => k !== keep) })
  }
  const current = store.get(queueAtom)[store.get(indexAtom)]
  store.set(queueAtom, current ? [current] : [])
  store.set(indexAtom, current ? 0 : -1)
}

/** Returns the new entries' keys (for Undo). An empty queue just starts playing them. */
export function addToQueue(tracks: Track[], playNext = false): string[] {
  if (isRemote()) {
    // The player makes the entries, so there are no keys to undo with here.
    sendCommand({ kind: playNext ? 'PlayNext' : 'AddToQueue', trackIds: tracks.map((t) => t.id) })
    return []
  }
  const queue = store.get(queueAtom)
  const index = store.get(indexAtom)
  const items = tracks.map(addedItem)
  if (!queue.length) {
    playTracks(tracks)
    return store.get(queueAtom).map((i) => i.key)
  }
  store.set(queueAtom, playNext ? [...queue.slice(0, index + 1), ...items, ...queue.slice(index + 1)] : [...queue, ...items])
  return items.map((i) => i.key)
}

/** Sign out: stop and forget the queue, so the next user starts clean. */
export function reset() {
  localPlayer = false
  unshuffled = null
  stop()
  store.set(queueAtom, [])
  store.set(indexAtom, -1)
  store.set(interludeAtom, null)
  store.set(contextAtom, null)
  store.set(moreLikeThisAtom, [])
  syncMediaSession()
}

/** Undo for Play next / Add to queue. */
export function removeManyFromQueue(keys: string[]) {
  if (isRemote()) return keys.length ? sendCommand({ kind: 'Remove', itemIds: keys }) : undefined
  for (const k of keys) removeFromQueue(k)
}

function stop() {
  // Cancels a load still waiting for its stream link: it would attach and play here after a Stop or release
  // (and, failing, skip the real player's track 2 s later).
  loadToken++
  prefetch.hold()
  audio.pause()
  void endPlay(false)
  detach()
  store.set(pausedAtom, true)
}

// MARK: loading

function detach() {
  gapless?.destroy()
  gapless = null
  hls?.destroy()
  hls = null
  startsAt = null
  linking = false
  streamStart = 0
  madeTo = Infinity
  audio.removeAttribute('src')
  audio.load()
  store.set(loadedAtom, null)
}

/** Loads the current entry; `at` starts it part-way in (seconds), for Play on and Play here. `relink`: the same track again, its stream was gone. */
async function load(autoplay: boolean, at = 0, relink = false) {
  const current = store.get(currentAtom)
  const token = ++loadToken
  prefetch.hold()
  if (!relink) {
    relinks = 0
    // A new entry, or the same one again: a new play. Part-way in (Play on, Play here) logs none, so a play is never
    // counted on two devices. A relink is the same play.
    void endPlay(false)
    startsPlay = at === 0 ? current?.key ?? null : null
  }
  detach()
  resetPlayed()
  store.set(positionAtom, at)
  store.set(durationAtom, current?.track.durationInSeconds ?? 0)
  store.set(playerErrorAtom, null)
  store.set(cantPlayAtom, false)
  if (!current) return stop()
  store.set(bufferingAtom, true)
  updatePosition()
  if (!relink) void loadMoreLikeThis(current.track)
  startsAt = at
  linking = true
  let stream: Stream
  try {
    stream = await streamLink(current.track, at)
  } catch (e) {
    if (token !== loadToken) return
    linking = false
    store.set(bufferingAtom, false)
    console.warn('[player] no stream for', current.track.id, e)
    // Unreachable server: the offline card says so, and skipping would only fail on every track.
    if (e instanceof APIError && e.status === 0) store.set(playerErrorAtom, e.message)
    else cantPlay()
    return
  }
  if (token !== loadToken) return
  linking = false
  linkedToken = token
  if (startsAt !== at) {
    at = startsAt
    // A converted stream that begins later, or that should: ask for the one of the new time
    if (at < stream.start || qualityFor(current.track)) return void load(autoplay, at, true)
  }
  const src = stream.link
  console.info('[player] loading', current.track.title, src)
  if (mse && wantsGapless(current.track) && gaplessMime(stream)) {
    const g = new Gapless(audio, gaplessHooks)
    gapless = g
    try {
      await g.start(current, stream, at)
    } catch (e) {
      if (token !== loadToken) return
      console.warn('[player] gapless start failed, using hls.js', e)
      g.destroy()
      gapless = null
      audio.removeAttribute('src')
      startHls(stream, startsAt ?? at)
    }
    if (token !== loadToken) return
    // A seek while it started
    if (gapless && startsAt !== null && startsAt !== at) gapless.seek(startsAt)
  } else if (mse) {
    startHls(stream, at)
  } else if (nativeHls) {
    streamStart = stream.start
    audio.src = src
    if (at > stream.start) audio.addEventListener('loadedmetadata', () => { audio.currentTime = at - stream.start }, { once: true })
  } else {
    store.set(playerErrorAtom, 'This browser can’t play streams.')
    return
  }
  audio.volume = store.get(volumeAtom)
  if (autoplay) void audio.play().catch(onPlayError)
  // Loaded paused: the next tracks' early requests can go now; playing, they go on `playing`.
  else prefetch.ready()
}

/** Plays the stream with hls.js from `at` (seconds of the track), once the server has made that much. */
function startHls(stream: Stream, at: number) {
  const src = stream.link
  const from = Math.max(0, at - stream.start)
  streamStart = stream.start
  madeTo = 0
  // The server's playlists are EVENT playlists that grow while it remuxes or encodes. hls.js treats them as live
  // and would start at the live edge and chase it; Coral wants on-demand playback from the start.
  const h = new Hls({
    enableWorker: true, lowLatencyMode: false, maxBufferLength: 60, startPosition: from,
    liveSyncDurationCount: 3, liveMaxLatencyDurationCount: 1e9,
  })
  hls = h
  h.on(Hls.Events.LEVEL_LOADED, (_e, { details }) => { if (hls === h) madeTo = details.live ? details.edge : Infinity })
  h.on(Hls.Events.ERROR, (_e, data) => {
    if (!data.fatal || hls !== h) return
    console.warn('[player] hls fatal error', data.type, data.details)
    // The job behind the link is gone (a server restart, a cancelled job): ask for the link again.
    if (data.type === Hls.ErrorTypes.NETWORK_ERROR && data.response?.code === 404) relink()
    else if (data.type === Hls.ErrorTypes.NETWORK_ERROR) h.startLoad()
    else if (data.type === Hls.ErrorTypes.MEDIA_ERROR) h.recoverMediaError()
    else cantPlay()
  })
  // Attached first: play() and pause() work on the element while it waits
  h.attachMedia(audio)
  if (from > 0) void untilMade(src, from, () => hls !== h).then((made) => { if (made) h.loadSource(src) })
  else h.loadSource(src)
}

/** Waits until the stream's playlist reaches `at`: hls.js would start at its end. False when `gone` (something else plays). */
async function untilMade(src: string, at: number, gone: () => boolean) {
  for (let tries = 0; !gone(); tries++) {
    try {
      const r = await fetch(src, { cache: 'no-store' })
      if (gone()) return false
      if (r.status === 404) {
        relink()
        return false
      }
      if (r.ok && segmentAt(parsePlaylist(await r.text(), new URL(src, location.href).toString()), at) !== null) return !gone()
      if (!tries) console.info('[player] waiting until the stream reaches', at)
    } catch (e) {
      console.warn('[player] playlist', e)
    }
    await new Promise((done) => setTimeout(done, 500))
  }
  return false
}

/** Loads the current track again from where it is, with a new link; after 3 in a row it can't play. */
function relink() {
  if (++relinks > 3) return cantPlay()
  console.info('[player] stream gone, asking for a new link')
  void load(!audio.paused || store.get(bufferingAtom), position(), true)
}

/** The gapless pipeline's view of the queue and its way back to the engine. */
const gaplessHooks = {
  upcoming(count: number) {
    const items = upNext(store.get(queueAtom), store.get(indexAtom), store.get(interludeAtom), store.get(repeatAtom), count)
    const i = items.findIndex((x) => !wantsGapless(x.track))
    return i < 0 ? items : items.slice(0, i)
  },
  link: (item: QueueItem) => streamLink(item.track),
  same: (a: QueueItem, b: QueueItem) => streamKey(a.key, a.track) === streamKey(b.key, b.track),
  onAdvance: advance,
  onFail: () => cantPlay(),
  current: () => store.get(currentAtom),
}

let advancing = false
/** The gapless path: the next track is heard now. The same state changes as next(true) and load(), without loading. */
function advance(item: QueueItem, offset: number) {
  // The join is measured as heard: the old play ends at the offset, the new one starts there.
  startPlay(item, plays.split(offset))
  advancing = true
  try {
    if (store.get(interludeAtom)) store.set(interludeAtom, null)
    const i = store.get(queueAtom).findIndex((x) => x.key === item.key)
    if (i >= 0) store.set(indexAtom, i)
  } finally {
    advancing = false
  }
  resetPlayed()
  relinks = 0
  store.set(positionAtom, position())
  store.set(durationAtom, item.track.durationInSeconds)
  store.set(loadedAtom, null)
  updateLoaded()
  store.set(cantPlayAtom, false)
  updatePosition()
  syncMediaSession()
  void loadMoreLikeThis(item.track)
  prefetch.ready()
}

/**
 * A queue edit sets the queue and the index one after the other: between them the next track looks different.
 * The run checks once, after the edit is done.
 */
let syncQueued = false
function syncSoon() {
  if (syncQueued) return
  syncQueued = true
  queueMicrotask(() => {
    syncQueued = false
    gapless?.sync()
  })
}

// A queue edit, shuffle, repeat or quality change: the gapless run drops tracks that no longer come next.
for (const a of [queueAtom, indexAtom, interludeAtom, repeatAtom, streamQualityAtom]) {
  store.sub(a, () => { if (!advancing) syncSoon() })
}

/** "Can’t play this track · skipping", then the next track 2 seconds later (iOS behaviour). */
function cantPlay() {
  const token = loadToken
  store.set(cantPlayAtom, true)
  store.set(bufferingAtom, false)
  void endPlay(false)
  console.warn('[player] can’t play', store.get(currentAtom)?.track.title, '· skipping in 2 s')
  setTimeout(() => {
    if (token === loadToken && store.get(cantPlayAtom)) next()
  }, 2000)
}

function onPlayError(e: unknown) {
  // Paused, or loaded again, before it played
  if (e instanceof DOMException && e.name === 'AbortError') return
  // Autoplay policies reject play() until the user has interacted; just show paused.
  console.info('[player] play() rejected', e)
  if (e instanceof DOMException && e.name === 'NotAllowedError') onPlayRejected?.()
  store.set(pausedAtom, true)
  store.set(bufferingAtom, false)
}

export async function loadMoreLikeThis(track: Track) {
  store.set(moreLikeThisAtom, [])
  store.set(moreLikeThisForAtom, null)
  if (sharedToken) return
  try {
    const recs = await get(api.GET('/api/tracks/{trackId}/recommendations', { params: { path: { trackId: track.id } } }))
    if (store.get(currentAtom)?.track.id === track.id) store.set(moreLikeThisAtom, (recs ?? []).filter((t) => t.id !== track.id))
  } catch (e) {
    console.info('[player] no recommendations', e)
  }
  if (store.get(currentAtom)?.track.id === track.id) store.set(moreLikeThisForAtom, track.id)
}

/** ∞: when the queue runs out, More like this carries on (appended to the queue so Previous works). */
function continueWithAutoplay() {
  let recs = store.get(moreLikeThisAtom)
  const queued = new Set(store.get(queueAtom).map((i) => i.track.id))
  recs = recs.filter((t) => !queued.has(t.id)).slice(0, 10)
  if (!recs.length) return stop()
  const queue = store.get(queueAtom)
  const seed = store.get(moreLikeThisForAtom) ?? store.get(currentAtom)?.track.id ?? null
  store.set(queueAtom, [...queue, ...recs.map((t) => item(t, true, seed))])
  playIndex(queue.length)
}

// MARK: element events

audio.addEventListener('playing', () => {
  store.set(pausedAtom, false)
  store.set(bufferingAtom, false)
})
audio.addEventListener('play', () => store.set(pausedAtom, false))
audio.addEventListener('playing', () => onStarted?.())
// The audio is there: from here on the element's time counts.
for (const e of ['playing', 'seeked']) audio.addEventListener(e, () => { if (!linking) startsAt = null })
audio.addEventListener('canplay', () => { if (audio.paused) store.set(bufferingAtom, false) })
// The track starts playing here: log its play.
audio.addEventListener('playing', () => {
  const cur = store.get(currentAtom)
  if (localPlayer && cur && startsPlay === cur.key) startPlay(cur, new ListenedTime(audio.currentTime))
})
// The current track's request has returned and it plays: the next tracks' early requests can go.
audio.addEventListener('playing', () => { if (linkedToken === loadToken && localPlayer) prefetch.ready() })
// The stream plays: a new link (after a 404) worked, so only new links in a row count.
audio.addEventListener('playing', () => { if (linkedToken === loadToken) relinks = 0 })
audio.addEventListener('pause', () => store.set(pausedAtom, true))
// Also fires when the audio ends.
audio.addEventListener('pause', () => { plays.heard(audio.currentTime); plays.report() })
audio.addEventListener('seeking', () => plays.jump())
// The seek is done: count from where it landed.
audio.addEventListener('seeked', () => plays.heard(audio.currentTime))
// The tab closes or goes into the back/forward cache.
window.addEventListener('pagehide', () => { plays.heard(audio.currentTime); plays.report() })
audio.addEventListener('waiting', () => store.set(bufferingAtom, true))
audio.addEventListener('timeupdate', () => {
  const t = position()
  // Only small forward steps count as playing: the first report after a change, seeks and stale reports don't.
  if (lastTime !== null && t > lastTime && t - lastTime < 1.5) played += t - lastTime
  lastTime = t
  store.set(positionAtom, t)
  plays.heard(audio.currentTime)
})
for (const e of ['progress', 'seeked']) audio.addEventListener(e, updateLoaded)
// The length comes from the track: a growing playlist reports only what's been made so far.
audio.addEventListener('ended', () => next(true))
audio.addEventListener('error', () => {
  if (!audio.getAttribute('src') && !hls) return
  console.warn('[player] media error', audio.error)
  // Native HLS: a network error can be a job the server no longer has.
  if (!hls && !gapless && audio.error?.code === MediaError.MEDIA_ERR_NETWORK) return relink()
  cantPlay()
})
audio.volume = store.get(volumeAtom)

// MARK: media keys and the OS media controls

for (const e of ['play', 'pause', 'playing', 'seeked', 'ratechange', 'loadedmetadata']) audio.addEventListener(e, updatePosition)
prefetch.setupPrefetch(() => localPlayer && !isRemote())
setupMediaSession({
  play, pause, next: () => next(), previous, seek,
  isLocalPlayer: () => localPlayer,
  position,
  rate: () => audio.playbackRate,
})

// Development: lets automated checks read the element's state.
if (import.meta.env.DEV) Object.assign(window, { __coral: { audio, store, hls: () => hls, gapless: () => gapless?.state() ?? null, mediaSession: mediaSessionState } })
