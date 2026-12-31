import Hls from 'hls.js'
import { getDefaultStore } from 'jotai'
import { api, get, type Track } from '../api/client'
import { isLossless } from '../lib/audioFormat'
import { streamQualityAtom } from '../state/atoms'
import { sharedToken } from './shared'

/**
 * Stream links from GET /api/stream/tracks/{id}: playback and the early requests for the next tracks build the
 * query here, so both send the same delivery, codecs and quality and the server reuses one job.
 */

const store = getDefaultStore()
const probe = typeof document === 'undefined' ? null : document.createElement('audio')

/** hls.js can play here: MediaSource, or ManagedMediaSource on iPhone Safari. */
export const mse = Hls.isSupported()
/** The gapless path needs the plain MediaSource (see docs/plans/368-…). */
const MS = typeof window !== 'undefined' && 'MediaSource' in window ? window.MediaSource : undefined

/** What this browser decodes inside fMP4 (or TS for MP3). */
export const codecs = (() => {
  const ok = (t: string) => (MS ? MS.isTypeSupported(t) : probe?.canPlayType(t) !== '')
  const list = ['aac']
  if (ok('audio/mp4; codecs="flac"') || ok('audio/mp4; codecs="fLaC"')) list.push('flac')
  if (ok('audio/mp4; codecs="opus"')) list.push('opus')
  if (ok('audio/mp4; codecs="alac"')) list.push('alac')
  list.push('mp3')
  return list.join(',')
})()

/** Settings › Streaming quality: AAC at that bitrate for lossless sources; lossy sources are never re-encoded. */
export function qualityFor(track: Track) {
  const q = store.get(streamQualityAtom)
  return q !== 'original' && isLossless(track.format.codec) ? `aac:${q}` : undefined
}

export interface Stream {
  /** On this origin (the /api proxy). */
  link: string
  codec: string
  container: string
  /** Where the audio begins, in seconds of the track. */
  start: number
}

/** From here on a stream the server converts starts at the time asked for. Before it, waiting for the audio is as fast. */
const startsThereFrom = 60

/** `at`: where it will play, in seconds. A converted stream may begin there: converting an hour takes minutes. */
export async function streamLink(track: Track, at = 0): Promise<Stream> {
  // A link without downloads converts lossless tracks whatever is asked for. A stream that isn't converted ignores `start`.
  const start = (qualityFor(track) || sharedToken) && at >= startsThereFrom ? Math.floor(at) : undefined
  const mp3 = track.format.codec?.toLowerCase() === 'mp3'
  const query = { delivery: mp3 && mse ? 'hls:ts' : 'hls:fmp4', codecs, quality: qualityFor(track), start }
  const res = await get(sharedToken
    ? api.GET('/api/shared/{token}/tracks/{key}/stream', { params: { path: { token: sharedToken, key: track.id }, query } })
    : api.GET('/api/stream/tracks/{trackId}', { params: { path: { trackId: track.id }, query } }))
  // The server builds links from the host it was reached on; keep them on this origin (the /api proxy).
  const u = new URL(res.link, location.href)
  return { link: u.pathname + u.search, codec: res.codec.toLowerCase(), container: res.container.toLowerCase(), start: res.start ?? 0 }
}

const mimes: Record<string, string> = { flac: 'audio/mp4; codecs="flac"', alac: 'audio/mp4; codecs="alac"' }

/** The first guess, before the link: a lossless source at original quality, where MediaSource exists. */
export function wantsGapless(track: Track) {
  return !!MS && isLossless(track.format.codec) && qualityFor(track) === undefined
}

/** The SourceBuffer type for a stream that can join the gapless run, or null for today's hls.js path. */
export function gaplessMime(s: Stream): string | null {
  const mime = s.container === 'fmp4' ? mimes[s.codec] : undefined
  return mime && MS?.isTypeSupported(mime) ? mime : null
}

/** A key for "this entry (or track) at this quality": a changed quality means a different stream. */
export const streamKey = (key: string, track: Track) => `${key}|${qualityFor(track) ?? 'original'}`
