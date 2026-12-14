import type { Artwork } from '../api/client'
import type { PlaybackCommand, PlaybackState } from '../remote/types'

/**
 * Pure mapping for the OS media controls (mediaSession.ts): no DOM, no Jotai, so it can be unit tested
 * (tests/clients/Coral.Web.Tests).
 */

/** Who shows the OS controls: this tab plays ('local'), it controls another device ('remote'), or neither. */
export type SessionMode = 'local' | 'remote' | 'none'

/**
 * The remote device's position as the hub last reported it: positionMs was true at `at` (local clock, ms).
 * Null while this tab doesn't control another device.
 */
export interface RemoteClock {
  positionMs: number
  at: number
  isPlaying: boolean
}

export function sessionMode(s: { localPlayer: boolean, remote: boolean, clock: RemoteClock | null, hasTrack: boolean }): SessionMode {
  if (s.localPlayer && !s.remote) return 'local'
  if (s.remote && s.clock && s.hasTrack) return 'remote'
  return 'none'
}

/**
 * The clock for a tab that controls another player: the hub says a device is active and this tab isn't the player.
 * That includes a mirror of another tab of this browser (activeDeviceId is this browser's), which sends its commands
 * through the hub too. Not from the device list, which may not have the device yet.
 */
export function remoteClock(state: PlaybackState | null, s: { remote: boolean, clockOffset: number }): RemoteClock | null {
  if (!s.remote || !state?.activeDeviceId) return null
  return { positionMs: state.positionMs, at: Date.parse(state.updatedAt) - s.clockOffset, isPlaying: state.isPlaying }
}

/** Where the remote is now, in seconds: extrapolated from the report while it plays, clamped to the track. */
export function remotePosition(clock: RemoteClock, duration: number, now: number) {
  const ms = clock.positionMs + (clock.isPlaying ? Math.max(0, now - clock.at) : 0)
  const s = Math.max(0, ms / 1000)
  return duration > 0 ? Math.min(s, duration) : s
}

/** The OS scrubber for a remote: none without a length. A remote plays at 1× (PlaybackStateDto has no rate). */
export function remotePositionState(clock: RemoteClock, duration: number, now: number): MediaPositionState | null {
  if (!(duration > 0)) return null
  return { duration, position: remotePosition(clock, duration, now), playbackRate: 1 }
}

/** An OS button → the Play on command the in-page control sends. Null for what has no command. */
export function remoteCommand(action: MediaSessionAction, details: { seekTime?: number, seekOffset?: number }, position: number, duration: number): PlaybackCommand | null {
  const seek = (to: number): PlaybackCommand => {
    const clamped = Math.max(0, duration > 0 ? Math.min(to, duration) : to)
    return { kind: 'Seek', positionMs: Math.round(clamped * 1000) }
  }
  switch (action) {
    case 'play': return { kind: 'Play' }
    case 'pause': case 'stop': return { kind: 'Pause' }
    case 'nexttrack': return { kind: 'Next' }
    case 'previoustrack': return { kind: 'Previous' }
    case 'seekto': return details.seekTime === undefined ? null : seek(details.seekTime)
    case 'seekbackward': return seek(position - (details.seekOffset ?? 10))
    case 'seekforward': return seek(position + (details.seekOffset ?? 10))
    default: return null
  }
}

/**
 * The sizes /api/artwork/{id} offers: small and medium are square JPEG thumbnails (ArtworkService.Thumbnails); the
 * original is the source file as found, so its size and type aren't known. The endpoint needs no sign-in, so the OS
 * can load the absolute links itself.
 */
export function artworkImages(a: Artwork | undefined, origin: string): MediaImage[] {
  if (!a) return []
  const sizes: { link: string | undefined, sizes?: string, type?: string }[] = [
    { link: a.small, sizes: '100x100', type: 'image/jpeg' },
    { link: a.medium, sizes: '300x300', type: 'image/jpeg' },
    { link: a.original },
  ]
  return sizes.filter((s) => s.link).map(({ link, sizes, type }) => ({
    src: new URL(link!, origin).href,
    ...(sizes ? { sizes } : {}),
    ...(type ? { type } : {}),
  }))
}

/** What MediaMetadata gets for a track: the same in local and remote mode. */
export function metadataInit(t: { title: string, album: { name: string } }, artists: string, artwork: Artwork | undefined, origin: string): MediaMetadataInit {
  return { title: t.title, artist: artists, album: t.album.name, artwork: artworkImages(artwork, origin) }
}
