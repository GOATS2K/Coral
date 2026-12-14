import { getDefaultStore } from 'jotai'
import type { Artwork, Track } from '../api/client'
import { trackArtists, trackArtwork } from '../lib/albums'
import { albumsAtom, currentAtom, durationAtom, pausedAtom } from '../state/atoms'
import { isRemote, remoteAtom } from '../state/remote'

/**
 * The OS media controls (media keys, Now Playing, the browser's media controls) through navigator.mediaSession.
 *
 * Only the tab that plays audio owns them: the hub writes the same player atoms on a Play on mirror tab (or one that
 * controls another device), so every update checks owns() and clears the controls otherwise.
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

const owns = () => !!controls?.isLocalPlayer() && !isRemote()

/**
 * The sizes /api/artwork/{id} offers: small and medium are square JPEG thumbnails (ArtworkService.Thumbnails); the
 * original is the source file as found, so its size and type aren't known. The endpoint needs no sign-in, so the OS
 * can load the absolute links itself.
 */
function artworkImages(a: Artwork | undefined): MediaImage[] {
  if (!a) return []
  const sizes: { link: string | undefined, sizes?: string, type?: string }[] = [
    { link: a.small, sizes: '100x100', type: 'image/jpeg' },
    { link: a.medium, sizes: '300x300', type: 'image/jpeg' },
    { link: a.original },
  ]
  return sizes.filter((s) => s.link).map(({ link, sizes, type }) => ({
    src: new URL(link!, location.origin).href,
    ...(sizes ? { sizes } : {}),
    ...(type ? { type } : {}),
  }))
}

function setMetadata(track: Track | null) {
  if (!track) {
    if (metadataKey !== null) navigator.mediaSession.metadata = null
    metadataKey = null
    return
  }
  const artwork = artworkImages(trackArtwork(track, store.get(albumsAtom)))
  const key = `${track.id}|${artwork.map((i) => i.src).join(',')}`
  if (key === metadataKey) return
  metadataKey = key
  navigator.mediaSession.metadata = new MediaMetadata({
    title: track.title,
    artist: trackArtists(track),
    album: track.album.name,
    artwork,
  })
}

function clear() {
  setMetadata(null)
  navigator.mediaSession.playbackState = 'none'
  lastPosition = null
  try {
    navigator.mediaSession.setPositionState()
  } catch { /* nothing to clear */ }
}

function updatePlaybackState() {
  if (!supported) return
  if (!owns() || !store.get(currentAtom)) return clear()
  navigator.mediaSession.playbackState = store.get(pausedAtom) ? 'paused' : 'playing'
}

function updateMetadata() {
  if (!supported) return
  if (!owns()) return clear()
  setMetadata(store.get(currentAtom)?.track ?? null)
}

/** The OS scrubber: the track's length (the growing HLS playlist's isn't it) and where the audio is. */
export function updatePosition() {
  if (!supported || !controls) return
  if (!owns() || !store.get(currentAtom)) return clear()
  const duration = store.get(durationAtom)
  if (!(duration > 0)) return
  const rate = controls.rate()
  const state: MediaPositionState = {
    duration,
    position: Math.max(0, Math.min(controls.position() || 0, duration)),
    playbackRate: rate > 0 ? rate : 1,
  }
  try {
    navigator.mediaSession.setPositionState(state)
    lastPosition = state
  } catch (e) {
    console.info('[mediaSession] setPositionState rejected', state, e)
  }
}

/** Sets everything from the player atoms when this tab is the player, clears it otherwise. */
export function sync() {
  updateMetadata()
  updatePlaybackState()
  updatePosition()
}

function handle(action: MediaSessionAction, handler: MediaSessionActionHandler) {
  try {
    navigator.mediaSession.setActionHandler(action, handler)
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
  sync()
}

/** Development: what the OS controls were given, for automated checks. */
export function mediaSessionState() {
  if (!supported) return null
  const m = navigator.mediaSession.metadata
  return {
    metadata: m && { title: m.title, artist: m.artist, album: m.album, artwork: m.artwork.map((i) => ({ ...i })) },
    playbackState: navigator.mediaSession.playbackState,
    position: lastPosition,
  }
}
