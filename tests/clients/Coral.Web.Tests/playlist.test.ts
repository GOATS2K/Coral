import { describe, expect, test } from 'bun:test'
import { parsePlaylist, segmentAt } from '../../../src/clients/Coral.Web/src/player/playlist'

const base = 'http://coral.example/api/stream/hls/job/playlist.m3u8'
const growing = `#EXTM3U
#EXT-X-VERSION:7
#EXT-X-TARGETDURATION:5
#EXT-X-MEDIA-SEQUENCE:0
#EXT-X-PLAYLIST-TYPE:EVENT
#EXT-X-MAP:URI="init.mp4"
#EXTINF:5.015510,
playlist0.m4s
#EXTINF:4.911020,
playlist1.m4s
`

describe('parsePlaylist', () => {
  test('a growing playlist', () => {
    const p = parsePlaylist(growing, base)
    expect(p.initUrl).toBe('http://coral.example/api/stream/hls/job/init.mp4')
    expect(p.ended).toBe(false)
    expect(p.segments.map((s) => s.url)).toEqual([
      'http://coral.example/api/stream/hls/job/playlist0.m4s', 'http://coral.example/api/stream/hls/job/playlist1.m4s',
    ])
    expect(p.segments[1].start).toBeCloseTo(5.01551, 6)
  })
  test('an ended playlist', () => {
    const p = parsePlaylist(growing + '#EXTINF:1.5,\nplaylist2.m4s\n#EXT-X-ENDLIST\n', base)
    expect(p.ended).toBe(true)
    expect(p.segments).toHaveLength(3)
  })
  test('relative URIs on a path the page proxies', () => {
    expect(parsePlaylist(growing, 'http://localhost:5173/api/stream/hls/job/playlist.m3u8').segments[0].url)
      .toBe('http://localhost:5173/api/stream/hls/job/playlist0.m4s')
  })
})

describe('segmentAt', () => {
  test('finds the segment for a time', () => {
    const p = parsePlaylist(growing, base)
    expect(segmentAt(p, 0)).toBe(0)
    expect(segmentAt(p, 5.1)).toBe(1)
    expect(segmentAt(p, 20)).toBe(null)
    expect(segmentAt({ ...p, ended: true }, 20)).toBe(1)
  })
})
