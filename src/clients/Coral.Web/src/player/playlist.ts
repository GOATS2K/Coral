/**
 * A small parser for the server's HLS media playlists (fMP4: one EXT-X-MAP, then segments) and the lookups the
 * gapless pipeline needs. No Jotai or DOM imports, so the unit tests can load it.
 */
export interface Segment {
  url: string
  /** EXTINF, in seconds. */
  duration: number
  /** The sum of the EXTINFs before it. Only used to pick the segment for a seek: the audio's own timestamps place it. */
  start: number
}

export interface MediaPlaylist {
  initUrl: string | null
  segments: Segment[]
  /** EXT-X-ENDLIST: the playlist will not grow any more. */
  ended: boolean
}

export function parsePlaylist(text: string, base: string): MediaPlaylist {
  const resolve = (u: string) => new URL(u, base).toString()
  const segments: Segment[] = []
  let initUrl: string | null = null
  let ended = false
  let duration: number | null = null
  let start = 0
  for (const raw of text.split('\n')) {
    const line = raw.trim()
    if (!line) continue
    if (line.startsWith('#EXT-X-MAP:')) {
      const m = /URI="([^"]+)"/.exec(line)
      if (m) initUrl = resolve(m[1])
    } else if (line.startsWith('#EXTINF:')) {
      duration = parseFloat(line.slice('#EXTINF:'.length))
    } else if (line === '#EXT-X-ENDLIST') {
      ended = true
    } else if (!line.startsWith('#') && duration !== null) {
      segments.push({ url: resolve(line), duration, start })
      start += duration
      duration = null
    }
  }
  return { initUrl, segments, ended }
}

/** The segment that holds `seconds` (track time); the last one past the end; null when the playlist doesn't reach it yet. */
export function segmentAt(p: MediaPlaylist, seconds: number): number | null {
  if (!p.segments.length) return null
  for (let i = 0; i < p.segments.length; i++) {
    const s = p.segments[i]
    if (seconds < s.start + s.duration) return i
  }
  return p.ended ? p.segments.length - 1 : null
}
