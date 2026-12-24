import Hls from 'hls.js'
import { getDefaultStore } from 'jotai'
import { api, get, type Track } from '../api/client'
import { streamQualityAtom } from '../state/atoms'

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

const lossless = new Set(['flac', 'alac', 'pcm', 'wav', 'aiff', 'wavpack', 'ape', 'dsd', 'wmalossless'])

/** Settings › Streaming quality: AAC at that bitrate for lossless sources; lossy sources are never re-encoded. */
export function qualityFor(track: Track) {
  const q = store.get(streamQualityAtom)
  return q !== 'original' && lossless.has(track.format.codec?.toLowerCase() ?? '') ? `aac:${q}` : undefined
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
  const start = qualityFor(track) && at >= startsThereFrom ? Math.floor(at) : undefined
  const mp3 = track.format.codec?.toLowerCase() === 'mp3'
  const res = await get(api.GET('/api/stream/tracks/{trackId}', {
    params: { path: { trackId: track.id }, query: { delivery: mp3 && mse ? 'hls:ts' : 'hls:fmp4', codecs, quality: qualityFor(track), start } },
  }))
  // The server builds links from the host it was reached on; keep them on this origin (the /api proxy).
  const u = new URL(res.link, location.href)
  return { link: u.pathname + u.search, codec: res.codec.toLowerCase(), container: res.container.toLowerCase(), start: res.start ?? 0 }
}

const mimes: Record<string, string> = { flac: 'audio/mp4; codecs="flac"', alac: 'audio/mp4; codecs="alac"' }

/** The first guess, before the link: a lossless source at original quality, where MediaSource exists. */
export function wantsGapless(track: Track) {
  return !!MS && lossless.has(track.format.codec?.toLowerCase() ?? '') && qualityFor(track) === undefined
}

/** The SourceBuffer type for a stream that can join the gapless run, or null for today's hls.js path. */
export function gaplessMime(s: Stream): string | null {
  const mime = s.container === 'fmp4' ? mimes[s.codec] : undefined
  return mime && MS?.isTypeSupported(mime) ? mime : null
}

/** A key for "this entry (or track) at this quality": a changed quality means a different stream. */
export const streamKey = (key: string, track: Track) => `${key}|${qualityFor(track) ?? 'original'}`
