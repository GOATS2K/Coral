import { test as base, type Page, type Route } from '@playwright/test'
import { readFile } from 'node:fs/promises'
import { join } from 'node:path'
import type { components } from '../src/api/schema.d.ts'

type S = components['schemas']

/** Runs against the real server `bun dev` proxies to (CORAL_E2E=coral), or a mocked API (the default, and CI). */
export const real = process.env.CORAL_E2E === 'coral'

// MARK: fake library

const artist: S['SimpleArtistDto'] = { id: '00000000-0000-4000-8000-0000000000a1', name: 'Tidal Lines', favorited: false }
const genre: S['GenreDto'] = { id: '00000000-0000-4000-8000-0000000000e1', name: 'Ambient' }

function album(n: number, name: string): S['AlbumDto'] {
  const id = `00000000-0000-4000-8000-00000000010${n}`
  const tracks = [1, 2, 3].map((t): S['SimpleTrackDto'] => ({
    id: `00000000-0000-4000-8000-0000000${n}100${t}`, title: `${name} ${t}`, durationInSeconds: 4,
    trackNumber: t, discNumber: 1, sortIndex: t, album: { id, name },
    artists: [{ ...artist, role: 'Main' }], genres: [genre], favorited: false,
    format: { codec: 'aac', sampleRate: 44100, bitrate: 48000, channels: 1 },
  }))
  return { id, name, artists: [artist], type: 'Album', releaseYear: 2020 + n, createdAt: `2026-12-0${n}T12:00:00Z`, favorited: false, tracks, genres: [genre] }
}

export const albums = [album(1, 'Low Tide'), album(2, 'Salt Marsh'), album(3, 'Harbour Lights')]
const simple = albums.map((a): S['SimpleAlbumDto'] => ({
  id: a.id, name: a.name, artists: a.artists, type: a.type, releaseYear: a.releaseYear, createdAt: a.createdAt, favorited: a.favorited,
}))
const tracks = albums.flatMap((a) => (a.tracks ?? []).map((t): S['TrackDto'] => ({ ...t, album: simple.find((x) => x.id === a.id)! })))

/** Search over the fake library: names that contain the query, the first match as the top result. */
function search(query: string): S['SearchResultPaginatedCustomData'] {
  const has = (name: string) => name.toLowerCase().includes(query.trim().toLowerCase())
  const artists = has(artist.name) ? [artist] : []
  const foundAlbums = simple.filter((a) => has(a.name))
  const foundTracks = tracks.filter((t) => has(t.title))
  const topResult: S['SearchTopResult'] | undefined = artists.length ? { kind: 'Artist', artist }
    : foundAlbums.length ? { kind: 'Album', album: foundAlbums[0] }
      : foundTracks.length ? { kind: 'Track', track: foundTracks[0] } : undefined
  const count = artists.length + foundAlbums.length + foundTracks.length
  return {
    availableRecords: 0, totalRecords: count, resultCount: count,
    data: {
      topResult, artists, albums: foundAlbums, tracks: foundTracks,
      totalArtists: artists.length, totalAlbums: foundAlbums.length, totalTracks: foundTracks.length,
    },
  }
}
const user: S['UserDto'] = { id: '00000000-0000-4000-8000-0000000000b1', username: 'tester', role: 'Admin' }
const status: S['AuthStatusResponse'] = { requiresSetup: false, isAuthenticated: true, localSignInAvailable: false }
const stream: S['StreamDto'] = {
  link: '/e2e-stream/playlist.m3u8', delivery: 'hls:fmp4', container: 'fmp4', codec: 'aac', sourceCodec: 'aac', transcoded: false,
}
const streamDir = join(import.meta.dirname, 'fixtures', 'stream')

// MARK: routes

type Answer = { json: unknown } | { status: number }
const routes: [method: string, path: RegExp, answer: (m: RegExpMatchArray, url: URL) => Answer][] = [
  ['GET', /^\/api\/search$/, (_, url) => ({ json: search(url.searchParams.get('query') ?? '') })],
  ['GET', /^\/api\/Auth\/status$/, () => ({ json: status })],
  ['GET', /^\/api\/Auth\/me$/, () => ({ json: user })],
  ['GET', /^\/api\/albums\/all$/, () => ({ json: simple })],
  ['GET', /^\/api\/albums\/recently-added$/, () => ({ json: simple })],
  ['GET', /^\/api\/albums\/([^/]+)\/recommendations$/, () => ({ json: [] })],
  ['GET', /^\/api\/albums\/([^/]+)$/, (m) => {
    const a = albums.find((x) => x.id === m[1])
    return a ? { json: a } : { status: 404 }
  }],
  ['GET', /^\/api\/artists\/([^/]+)$/, () => ({ json: { ...artist, releases: simple, featuredIn: [], remixerIn: [], inCompilation: [] } satisfies S['ArtistDto'] })],
  ['GET', /^\/api\/history\/albums\/most-played$/, () => ({ json: [] })],
  ['GET', /^\/api\/history\/recommendations\/albums$/, () => ({ json: [] })],
  ['GET', /^\/api\/playlists$/, () => ({ json: [] })],
  ['GET', /^\/api\/recommendations\/excluded-tracks$/, () => ({ json: [] })],
  ['GET', /^\/api\/tracks\/([^/]+)\/recommendations$/, () => ({ json: [] })],
  ['GET', /^\/api\/stream\/tracks\/([^/]+)$/, () => ({ json: stream })],
  ['GET', /^\/api\/Devices$/, () => ({ json: [] })],
  ['POST', /^\/api\/history\/plays$/, () => ({ status: 204 })],
]

async function answer(route: Route, unmocked: string[]) {
  const req = route.request()
  const url = new URL(req.url())
  const path = url.pathname
  for (const [method, re, fn] of routes) {
    const m = req.method() === method ? path.match(re) : null
    if (!m) continue
    const a = fn(m, url)
    return 'json' in a ? route.fulfill({ json: a.json }) : route.fulfill({ status: a.status })
  }
  unmocked.push(`${req.method()} ${path}`)
  return route.fulfill({ status: 404, json: { error: 'Not mocked' } })
}

/** Routes /api to the fake library and serves the HLS fixture. */
async function mock(page: Page, unmocked: string[]) {
  // URL tests on the path: a glob like **/api/** would also catch Vite's /src/api/ modules.
  await page.route((u) => u.pathname.startsWith('/api/'), (r) => answer(r, unmocked))
  await page.route((u) => u.pathname.startsWith('/e2e-stream/'), async (r) => {
    const name = new URL(r.request().url()).pathname.split('/').pop() ?? ''
    const type = name.endsWith('.m3u8') ? 'application/vnd.apple.mpegurl' : 'video/mp4'
    await r.fulfill({ body: await readFile(join(streamDir, name)), contentType: type })
  })
}

/**
 * `page` with the mocked API (unless CORAL_E2E=coral). Every API call that has no mock answers 404 and is listed
 * at the end of the test, so a missing mock is easy to spot. `errors` collects the page's console errors.
 */
export const test = base.extend<{ errors: string[] }>({
  errors: async ({ page }, provide) => {
    const errors: string[] = []
    page.on('console', (m) => {
      if (m.type() !== 'error') return
      // The Play on hub (/hubs) is cut off, so its connection errors are expected.
      if (m.location().url.includes('/hubs/') || /negotiation|start the connection/.test(m.text())) return
      errors.push(m.text())
    })
    page.on('pageerror', (e) => errors.push(e.message))
    await provide(errors)
  },
  page: async ({ page }, provide, info) => {
    const unmocked: string[] = []
    // Play on (/hubs) is cut off in both modes: on the real server it would join this page to other runs' sessions
    // of the same user, and the page would mirror their player.
    await page.route((u) => u.pathname.startsWith('/hubs/'), (r) => r.abort())
    if (!real) await mock(page, unmocked)
    await provide(page)
    if (unmocked.length) {
      const list = [...new Set(unmocked)].join(', ')
      info.annotations.push({ type: 'unmocked', description: list })
      console.info(`[e2e] ${info.title}: no mock for ${list}`)
    }
  },
})

export { expect } from '@playwright/test'
