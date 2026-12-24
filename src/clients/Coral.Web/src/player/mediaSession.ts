import { getDefaultStore } from 'jotai'
import type { Track } from '../api/client'
import { trackArtists, trackArtwork } from '../lib/albums'
import { albumsAtom, currentAtom, durationAtom, pausedAtom } from '../state/atoms'
import { isRemote, remoteAtom, remoteClockAtom, sendCommand } from '../state/remote'
import * as keepAlive from './keepAlive'
import { metadataInit, remoteCommand, remotePosition, remotePositionState, sessionMode } from './mediaSessionMapping'

/**
 * The OS media controls (media keys, Now Playing, the browser's media controls) through navigator.mediaSession.
 *
 * Two tabs can show them (mode()):
 * - 'local': the tab that plays audio, from its audio element;
 * - 'remote': a tab that controls another player with Play on (another device, or another tab of this browser): the hub
 *   mirrors its state into the same player atoms and remoteClockAtom, and the OS buttons send hub commands. Browsers
 *   only show a session for a page that plays, so an inaudible keep-alive clip plays while the remote does.
 * Every other tab (nothing playing anywhere) clears them.
 */

export interface MediaControls {
  play: () => void
  pause: () => void
  next: () => void
  previous: () => void
  seek: (seconds: number) => void
  /** This tab is the player (the engine's localPlayer, a plain variable). */
  isLocalPlayer: () => boolean
  /** The audio element's position and rate. */
  position: () => number
  rate: () => number
}

const store = getDefaultStore()
const supported = typeof navigator !== 'undefined' && 'mediaSession' in navigator
let controls: MediaControls | null = null
/** What was last set, so a re-render of the same track doesn't make the OS fetch the cover again. */
let metadataKey: string | null = null
let lastPosition: MediaPositionState | null = null

const mode = () => sessionMode({
  localPlayer: !!controls?.isLocalPlayer(),
  remote: isRemote(),
  clock: store.get(remoteClockAtom),
  hasTrack: !!store.get(currentAtom),
})

function setMetadata(track: Track | null) {
  if (!track) {
    if (metadataKey !== null) navigator.mediaSession.metadata = null
    metadataKey = null
    return
  }
  const init = metadataInit(track, trackArtists(track), trackArtwork(track, store.get(albumsAtom)), location.origin)
  const key = `${track.id}|${init.artwork!.map((i) => i.src).join(',')}`
  if (key === metadataKey) return
  metadataKey = key
  navigator.mediaSession.metadata = new MediaMetadata(init)
}

function clear() {
  keepAlive.stop()
  setMetadata(null)
  navigator.mediaSession.playbackState = 'none'
  lastPosition = null
  try {
    navigator.mediaSession.setPositionState()
  } catch { /* nothing to clear */ }
}

function updatePlaybackState() {
  if (!supported) return
  const m = mode()
  if (m === 'none' || !store.get(currentAtom)) return clear()
  const paused = store.get(pausedAtom)
  // The keep-alive follows the remote, so the OS shows it playing or paused; never while this tab plays itself.
  if (m === 'local') keepAlive.stop()
  else if (paused) keepAlive.pause()
  else keepAlive.start()
  navigator.mediaSession.playbackState = paused ? 'paused' : 'playing'
}

function updateMetadata() {
  if (!supported) return
  if (mode() === 'none') return clear()
  setMetadata(store.get(currentAtom)?.track ?? null)
}

function setPosition(state: MediaPositionState) {
  try {
    navigator.mediaSession.setPositionState(state)
    lastPosition = state
  } catch (e) {
    console.info('[mediaSession] setPositionState rejected', state, e)
  }
}

/**
 * The OS scrubber: the track's length (the growing HLS playlist's isn't it) and where the audio is, or for a remote,
 * where its last report puts it (the OS extrapolates in between; each hub state corrects it).
 */
export function updatePosition() {
  if (!supported || !controls) return
  const m = mode()
  if (m === 'none' || !store.get(currentAtom)) return clear()
  const duration = store.get(durationAtom)
  if (m === 'remote') {
    const clock = store.get(remoteClockAtom)
    const state = clock && remotePositionState(clock, duration, Date.now())
    if (state) setPosition(state)
    return
  }
  if (!(duration > 0)) return
  const rate = controls.rate()
  setPosition({
    duration,
    position: Math.max(0, Math.min(controls.position() || 0, duration)),
    playbackRate: rate > 0 ? rate : 1,
  })
}

/** Sets everything from the player atoms for this tab's mode (local, remote), clears it otherwise. */
export function sync() {
  updateMetadata()
  updatePlaybackState()
  updatePosition()
}

function handle(action: MediaSessionAction, local: MediaSessionActionHandler) {
  try {
    navigator.mediaSession.setActionHandler(action, (d) => {
      // Next and Previous know a mix's tunes, so they go through the engine, which sends them on to a remote
      if (mode() !== 'remote' || action === 'nexttrack' || action === 'previoustrack') return local(d)
      const clock = store.get(remoteClockAtom)
      const duration = store.get(durationAtom)
      const c = remoteCommand(action, d, clock ? remotePosition(clock, duration, Date.now()) : 0, duration)
      if (c) sendCommand(c)
    })
  } catch {
    console.info('[mediaSession] this browser has no', action, 'action')
  }
}

/** Called once by the engine, with its commands (passed in, so this file doesn't import the engine back). */
export function setupMediaSession(c: MediaControls) {
  controls = c
  if (!supported) return
  const skip = (by: number) => {
    const duration = store.get(durationAtom)
    const to = Math.max(0, c.position() + by)
    c.seek(duration > 0 ? Math.min(to, duration) : to)
  }
  handle('play', () => c.play())
  handle('pause', () => c.pause())
  handle('stop', () => c.pause())
  handle('nexttrack', () => c.next())
  handle('previoustrack', () => c.previous())
  handle('seekto', (d) => { if (d.seekTime !== undefined) c.seek(d.seekTime) })
  handle('seekbackward', (d) => skip(-(d.seekOffset ?? 10)))
  handle('seekforward', (d) => skip(d.seekOffset ?? 10))

  store.sub(currentAtom, () => { updateMetadata(); updatePlaybackState() })
  store.sub(albumsAtom, updateMetadata)
  store.sub(pausedAtom, updatePlaybackState)
  store.sub(remoteAtom, sync)
  // Once per pushed hub state while controlling another device, and when control starts or ends.
  store.sub(remoteClockAtom, sync)
  store.sub(durationAtom, () => { if (mode() === 'remote') updatePosition() })
  sync()
}

/** Development: what the OS controls were given, for automated checks. */
export function mediaSessionState() {
  if (!supported) return null
  const m = navigator.mediaSession.metadata
  return {
    mode: mode(),
    keepAlive: keepAlive.playing(),
    metadata: m && { title: m.title, artist: m.artist, album: m.album, artwork: m.artwork.map((i) => ({ ...i })) },
    playbackState: navigator.mediaSession.playbackState,
    position: lastPosition,
  }
}
