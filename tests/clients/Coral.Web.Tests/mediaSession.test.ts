import { describe, expect, test } from 'bun:test'
import {
  artworkImages, metadataInit, remoteClock, remoteCommand, remotePosition, remotePositionState, sessionMode,
  type RemoteClock,
} from '../../../src/clients/Coral.Web/src/player/mediaSessionMapping'
import type { PlaybackState } from '../../../src/clients/Coral.Web/src/remote/types'

const origin = 'https://coral.example:8443'
const artwork = { small: '/api/artwork/1?size=Small', medium: '/api/artwork/1?size=Medium', original: '/api/artwork/1', colors: [] }

function state(s: Partial<PlaybackState>): PlaybackState {
  return {
    activeDeviceId: 'other', currentItemId: 'item', interlude: null, isPlaying: true, positionMs: 30_000,
    shuffle: false, unshuffledOrder: null, repeat: 'Off', autoplay: false, volume: null, context: null, revision: 1,
    updatedAt: '2026-12-14T12:00:00.000Z', serverTime: '2026-12-14T12:00:00.000Z',
    ...s,
  } as PlaybackState
}

describe('metadata in remote mode', () => {
  test('title, artists, album and absolute artwork links', () => {
    const m = metadataInit({ title: 'Song', album: { name: 'Album' } }, 'A, B', artwork, origin)
    expect(m.title).toBe('Song')
    expect(m.artist).toBe('A, B')
    expect(m.album).toBe('Album')
    expect(m.artwork).toEqual([
      { src: `${origin}/api/artwork/1?size=Small`, sizes: '100x100', type: 'image/jpeg' },
      { src: `${origin}/api/artwork/1?size=Medium`, sizes: '300x300', type: 'image/jpeg' },
      { src: `${origin}/api/artwork/1` },
    ])
  })

  test('the original has no size or type, missing links are left out, no artwork gives none', () => {
    const imgs = artworkImages({ ...artwork, small: '', medium: '' }, origin)
    expect(imgs).toEqual([{ src: `${origin}/api/artwork/1` }])
    expect(artworkImages(undefined, origin)).toEqual([])
  })
})

describe('hub state → remote clock', () => {
  test('another device: position at the report time on our clock', () => {
    const c = remoteClock(state({}), { remote: true, clockOffset: 2000 })
    expect(c).toEqual({ positionMs: 30_000, at: Date.parse('2026-12-14T12:00:00.000Z') - 2000, isPlaying: true })
  })

  test('a device not in the device list yet still counts (only the active id matters)', () => {
    expect(remoteClock(state({ activeDeviceId: 'brand-new' }), { remote: true, clockOffset: 0 })).not.toBeNull()
  })

  test('a mirror of another tab of this browser (its device is ours) counts too: it sends commands through the hub', () => {
    expect(remoteClock(state({ activeDeviceId: 'me' }), { remote: true, clockOffset: 0 })).not.toBeNull()
  })

  test('none when nobody plays or this tab is not remote', () => {
    expect(remoteClock(state({ activeDeviceId: null }), { remote: true, clockOffset: 0 })).toBeNull()
    expect(remoteClock(state({}), { remote: false, clockOffset: 0 })).toBeNull()
    expect(remoteClock(null, { remote: true, clockOffset: 0 })).toBeNull()
  })
})

describe('mode', () => {
  const clock: RemoteClock = { positionMs: 0, at: 0, isPlaying: true }
  test('local when this tab plays', () => {
    expect(sessionMode({ localPlayer: true, remote: false, clock: null, hasTrack: true })).toBe('local')
  })
  test('remote when controlling another device with a track', () => {
    expect(sessionMode({ localPlayer: false, remote: true, clock, hasTrack: true })).toBe('remote')
  })
  test('none without a clock, without a track, or with nothing at all', () => {
    expect(sessionMode({ localPlayer: false, remote: true, clock: null, hasTrack: true })).toBe('none')
    expect(sessionMode({ localPlayer: false, remote: true, clock, hasTrack: false })).toBe('none')
    expect(sessionMode({ localPlayer: false, remote: false, clock: null, hasTrack: false })).toBe('none')
  })
})

describe('remote position state', () => {
  const at = 1_000_000
  test('paused: the reported position, no extrapolation', () => {
    expect(remotePositionState({ positionMs: 30_000, at, isPlaying: false }, 200, at + 5000))
      .toEqual({ duration: 200, position: 30, playbackRate: 1 })
  })
  test('playing: extrapolated from the report time', () => {
    expect(remotePositionState({ positionMs: 30_000, at, isPlaying: true }, 200, at + 5000))
      .toEqual({ duration: 200, position: 35, playbackRate: 1 })
  })
  test('clamped to the duration and to 0', () => {
    expect(remotePositionState({ positionMs: 199_000, at, isPlaying: true }, 200, at + 5000)!.position).toBe(200)
    expect(remotePosition({ positionMs: -500, at, isPlaying: false }, 200, at)).toBe(0)
  })
  test('none without a duration', () => {
    expect(remotePositionState({ positionMs: 0, at, isPlaying: true }, 0, at)).toBeNull()
  })
})

describe('OS action → hub command', () => {
  test('transport buttons', () => {
    expect(remoteCommand('play', {}, 0, 200)).toEqual({ kind: 'Play' })
    expect(remoteCommand('pause', {}, 0, 200)).toEqual({ kind: 'Pause' })
    expect(remoteCommand('stop', {}, 0, 200)).toEqual({ kind: 'Pause' })
    expect(remoteCommand('nexttrack', {}, 0, 200)).toEqual({ kind: 'Next' })
    expect(remoteCommand('previoustrack', {}, 0, 200)).toEqual({ kind: 'Previous' })
  })
  test('seekto', () => {
    expect(remoteCommand('seekto', { seekTime: 42.5 }, 0, 200)).toEqual({ kind: 'Seek', positionMs: 42_500 })
    expect(remoteCommand('seekto', {}, 0, 200)).toBeNull()
    expect(remoteCommand('seekto', { seekTime: 500 }, 0, 200)).toEqual({ kind: 'Seek', positionMs: 200_000 })
  })
  test('seek back and forward: offset, 10 s default, clamped', () => {
    expect(remoteCommand('seekforward', { seekOffset: 5 }, 30, 200)).toEqual({ kind: 'Seek', positionMs: 35_000 })
    expect(remoteCommand('seekforward', {}, 30, 200)).toEqual({ kind: 'Seek', positionMs: 40_000 })
    expect(remoteCommand('seekbackward', {}, 30, 200)).toEqual({ kind: 'Seek', positionMs: 20_000 })
    expect(remoteCommand('seekbackward', {}, 4, 200)).toEqual({ kind: 'Seek', positionMs: 0 })
    expect(remoteCommand('seekforward', {}, 195, 200)).toEqual({ kind: 'Seek', positionMs: 200_000 })
  })
  test('actions without a command', () => {
    expect(remoteCommand('skipad', {}, 0, 200)).toBeNull()
  })
})
