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

/**
 * Low Tide's musical data: 1 has a tag key, BPM, mood, valence and energy, 2 an estimated key and BPM, no mood and
 * imported valence and energy, 3 nothing.
 * 2 is 3:20 long, so it can be analysed again (1 to 15 minutes); the others are 4 s.
 */
const musical: Record<number, Partial<S['SimpleTrackDto']>> = {
  1: { key: { camelot: '8A', name: 'A minor', source: 'Tag' }, bpm: 174.2, bpmSource: 'Tag', mood: { aggressive: 0.42, relaxed: 0.96, happy: 0.66 }, valence: 6.4, energy: 3.1 },
  2: { key: { camelot: '3B', name: 'Db major', source: 'Estimated' }, bpm: 127.6, bpmSource: 'Estimated', valence: 9.2, energy: 1, durationInSeconds: 200 },
}

function album(n: number, name: string): S['AlbumDto'] {
  const id = `00000000-0000-4000-8000-00000000010${n}`
  const tracks = [1, 2, 3].map((t): S['SimpleTrackDto'] => ({
    id: `00000000-0000-4000-8000-0000000${n}100${t}`, title: `${name} ${t}`, durationInSeconds: 4,
    trackNumber: t, discNumber: 1, sortIndex: t, album: { id, name },
    artists: [{ ...artist, role: 'Main' }], genres: [genre], favorited: false,
    format: { codec: 'aac', sampleRate: 44100, bitrate: 48000, channels: 1 },
    ...(n === 1 ? musical[t] : {}),
  }))
  return { id, name, artists: [artist], type: 'Album', releaseYear: 2020 + n, createdAt: `2026-12-0${n}T12:00:00Z`, favorited: false, trackCount: tracks.length, discCount: 1, tracks, genres: [genre] }
}

export const albums = [album(1, 'Low Tide'), album(2, 'Salt Marsh'), album(3, 'Harbour Lights')]
const simple = albums.map((a): S['SimpleAlbumDto'] => ({
  id: a.id, name: a.name, artists: a.artists, type: a.type, releaseYear: a.releaseYear, createdAt: a.createdAt, favorited: a.favorited,
  trackCount: a.trackCount, discCount: a.discCount,
}))
const tracks = albums.flatMap((a) => (a.tracks ?? []).map((t): S['TrackDto'] => ({ ...t, album: simple.find((x) => x.id === a.id)! })))

/**
 * The Tracks page's library: the albums' tracks and 1,200 more, with a 1-hour mix on Salt Marsh. Sorted and found
 * as the server does (/api/tracks/page), and shuffled (/api/tracks/shuffle).
 */
export const libraryTracks: S['SimpleTrackDto'][] = [
  ...albums.flatMap((a) => a.tracks ?? []),
  ...Array.from({ length: 1200 }, (_, i): S['SimpleTrackDto'] => ({
    ...albums[i % 3].tracks[0], id: `00000000-0000-4000-8000-0007${String(i + 1).padStart(8, '0')}`, title: `Tune ${i + 1}`,
  })),
  { ...albums[1].tracks[0], id: '00000000-0000-4000-8000-0000000f1a11', title: 'Long mix', durationInSeconds: 3600 },
]
const byTitle = (a: S['SimpleTrackDto'], b: S['SimpleTrackDto']) => a.title.localeCompare(b.title, undefined, { sensitivity: 'base', numeric: true })
/** The list the Tracks page shows for a Find text, in title order. */
export function trackList(find = '') {
  const q = find.trim().toLowerCase()
  return libraryTracks.filter((t) => !q || t.title.toLowerCase().includes(q) || t.album.name.toLowerCase().includes(q)).sort(byTitle)
}
/** The server's rule: with no Find text, no tracks over 20 minutes. */
export function shuffleList(find = '') {
  return trackList(find).filter((t) => find.trim() || t.durationInSeconds <= 1200)
}
/** Random tracks, as the server answers: up to `limit`, each once. */
function shuffle(url: URL): S['SimpleTrackDto'][] {
  const list = shuffleList(url.searchParams.get('find') ?? '')
  for (let i = list.length - 1; i > 0; i--) {
    const j = Math.floor(Math.random() * (i + 1));
    [list[i], list[j]] = [list[j], list[i]]
  }
  return list.slice(0, Number(url.searchParams.get('limit') ?? 500))
}

/** 450 tracks, albums and artists that only a search finds ("reef"): more than two pages of each. */
export const reef = Array.from({ length: 450 }, (_, i) => {
  const n = String(i + 1).padStart(3, '0')
  const by: S['SimpleArtistDto'] = { id: `00000000-0000-4000-8000-0000000a1${n}`, name: `Reef Artist ${n}`, favorited: false }
  const on: S['SimpleAlbumDto'] = { ...simple[i % 3], id: `00000000-0000-4000-8000-0000000a2${n}`, name: `Reef Album ${n}` }
  return { artist: by, album: on, track: { ...tracks[0], id: `00000000-0000-4000-8000-0000000a3${n}`, title: `Reef Track ${n}` } satisfies S['TrackDto'] }
})

/**
 * Search over the fake library: names that contain the query, the first match as the top result. Paged as the server
 * does: a type gives that list alone, and All gives artists, albums and the top result only on its first page.
 */
function search(url: URL): S['SearchResultPaginatedCustomData'] {
  const query = (url.searchParams.get('query') ?? '').trim().toLowerCase()
  const type = url.searchParams.get('type') ?? 'All'
  const offset = Number(url.searchParams.get('offset') ?? 0)
  const limit = Number(url.searchParams.get('limit') ?? 100)
  const has = (name: string) => name.toLowerCase().includes(query)
  const artists = [artist, ...reef.map((r) => r.artist)].filter((a) => has(a.name))
  const foundAlbums = [...simple, ...reef.map((r) => r.album)].filter((a) => has(a.name))
  const foundTracks = [...tracks, ...reef.map((r) => r.track)].filter((t) => has(t.title))
  const topResult: S['SearchTopResult'] | undefined = artists.length ? { kind: 'Artist', artist: artists[0] }
    : foundAlbums.length ? { kind: 'Album', album: foundAlbums[0] }
      : foundTracks.length ? { kind: 'Track', track: foundTracks[0] } : undefined
  const page = <T>(list: T[], of: string) => type === of || (type === 'All' && (of === 'Tracks' || !offset)) ? list.slice(offset, offset + limit) : []
  const data: S['SearchResult'] = {
    topResult: type === 'All' && !offset ? topResult : undefined,
    artists: page(artists, 'Artists'), albums: page(foundAlbums, 'Albums'), tracks: page(foundTracks, 'Tracks'),
    totalArtists: artists.length, totalAlbums: foundAlbums.length, totalTracks: foundTracks.length,
  }
  const [total, count] = type === 'Artists' ? [artists.length, data.artists.length]
    : type === 'Albums' ? [foundAlbums.length, data.albums.length] : [foundTracks.length, data.tracks.length]
  return { availableRecords: Math.max(0, total - offset - count), totalRecords: total, resultCount: count, data }
}
const user: S['UserDto'] = { id: '00000000-0000-4000-8000-0000000000b1', username: 'tester', role: 'Admin', hasPassword: true }
const status: S['AuthStatusResponse'] = { requiresSetup: false, isAuthenticated: true, localSignInAvailable: false, instanceId: 'e2e' }
const stream: S['StreamDto'] = {
  link: '/e2e-stream/playlist.m3u8', delivery: 'hls:fmp4', container: 'fmp4', codec: 'aac', sourceCodec: 'aac', transcoded: false, start: 0,
}
/** The server's build (Settings › About). */
export const serverVersion: S['ServerVersionDto'] = { version: '0.2.0', commit: '39acfc7d2b1e4f0a9c8b7a6d5e4f3a2b1c0d9e8f', date: '2026-12-15T12:00:00Z', latest: null }
const streamDir = join(import.meta.dirname, 'fixtures', 'stream')
const gaplessDir = join(import.meta.dirname, 'fixtures', 'gapless')

/**
 * Lossless tracks for the gapless tests (e2e/fixtures/make-gapless.sh): t1, t2 and t3 are one recording cut in 3
 * (44.1 kHz/16-bit FLAC), hr is 48 kHz/24-bit, long is 16 s. They are in no album; tests queue them through the engine.
 */
const gaplessFormats = { t1: [101437, 44100, 16], t2: [100003, 44100, 16], t3: [100671, 44100, 16], hr: [110017, 48000, 24], long: [705600, 44100, 16] } as const
export type GaplessName = keyof typeof gaplessFormats
export const gaplessTracks = Object.fromEntries(Object.entries(gaplessFormats).map(([name, [samples, sampleRate, bitDepth]], i) => [name, {
  ...albums[0].tracks[0], id: `00000000-0000-4000-8000-00000000f00${i + 1}`, title: `Gapless ${name}`, trackNumber: i + 1,
  durationInSeconds: samples / sampleRate, format: { codec: 'flac', sampleRate, bitDepth, bitrate: 700_000, channels: 1 },
} satisfies S['SimpleTrackDto']])) as Record<GaplessName, S['SimpleTrackDto']>
const gaplessById = new Map(Object.entries(gaplessTracks).map(([name, t]) => [t.id, name]))
/** An MP3 track (MPEG-TS delivery) for the stream request tests; it plays the AAC fixture. */
export const mp3Track: S['SimpleTrackDto'] = {
  ...albums[0].tracks[2], id: '00000000-0000-4000-8000-00000000f0a1', title: 'Lossy mp3', format: { codec: 'mp3', sampleRate: 44100, bitrate: 192000, channels: 2 },
}
function streamFor(trackId: string): S['StreamDto'] {
  const name = gaplessById.get(trackId)
  return name
    ? { link: `/e2e-gapless/${name}/playlist.m3u8`, delivery: 'hls:fmp4', container: 'fmp4', codec: 'flac', sourceCodec: 'flac', transcoded: false, start: 0 }
    : stream
}

/** One playlist, "Night Drive", with Low Tide 1. Each page gets its own copy, so adds in one test don't leak. */
export const playlistId = '00000000-0000-4000-8000-0000000000c1'
/** 55 tracks for a playlist's More like this (the mock answers [] unless a test routes them). */
export const suggestions = Array.from({ length: 55 }, (_, i): S['SimpleTrackDto'] => ({
  ...albums[1].tracks[i % 3], id: `00000000-0000-4000-8000-0009${String(i + 1).padStart(8, '0')}`, title: `Suggestion ${i + 1}`, trackNumber: i + 1,
}))
const tracksById = new Map([...albums.flatMap((a) => a.tracks), ...suggestions].map((t) => [t.id, t] as const))
let entryN = 0
function entry(trackId: string, position: number): S['PlaylistTrackDto'] {
  const track = tracksById.get(trackId)
  if (!track) throw new Error(`no track ${trackId}`)
  return { id: `00000000-0000-4000-8000-${String(++entryN).padStart(12, '0')}`, position, addedAt: '2026-12-10T12:00:00Z', track }
}
function newPlaylist(): S['PlaylistDto'] {
  return {
    id: playlistId, name: 'Night Drive', description: '', trackCount: 1, durationInSeconds: 4, artworks: [],
    createdAt: '2026-12-10T12:00:00Z', updatedAt: '2026-12-10T12:00:00Z', tracks: [entry(albums[0].tracks[0].id, 0)], gone: [],
  }
}
/** The server's answer: positions in order, the count and length from the entries. */
function settle(p: S['PlaylistDto']) {
  p.tracks.sort((a, b) => a.position - b.position).forEach((t, i) => { t.position = i })
  p.trackCount = p.tracks.length
  p.durationInSeconds = p.tracks.reduce((n, t) => n + t.track.durationInSeconds, 0)
  return p
}
function summary(p: S['PlaylistDto']): S['PlaylistSummaryDto'] {
  const { id, name, description, trackCount, durationInSeconds, artworks, createdAt, updatedAt } = p
  return { id, name, description, trackCount, durationInSeconds, artworks, createdAt, updatedAt }
}

/**
 * "Night Ferry Mix": 31 minutes for the library, on the 4 s stream. A test sets server.mix to give it a tracklist;
 * without one the album offers to make it.
 */
export const mixTrack: S['TrackDto'] = {
  ...tracks[0], id: '00000000-0000-4000-8000-00000000ab01', title: 'Night Ferry Mix', durationInSeconds: 1860,
  album: { ...simple[0], id: '00000000-0000-4000-8000-00000000ab00', name: 'Night Ferry' },
}
const mixAlbum: S['AlbumDto'] = { ...albums[0], id: mixTrack.album.id, name: 'Night Ferry', tracks: [{ ...mixTrack, album: { id: mixTrack.album.id, name: 'Night Ferry' } }] }
let tuneN = 0
export const tune = (start: number, to: Partial<S['MixTuneDto']> = {}): S['MixTuneDto'] => ({
  id: `00000000-0000-4000-8000-0000000d${String(++tuneN).padStart(4, '0')}`, start, end: 0, maybe: false, over: false, byUser: false, matches: [],
  ...to, title: to.title ?? to.track?.title ?? null, artist: to.artist ?? null,
})
export const mixOf = (tunes: S['MixTuneDto'][], to: Partial<S['MixDto']> = {}): S['MixDto'] => ({ track: mixTrack, state: 'Ready', revision: 1, edited: false, tunes, ...to })
/** The library's tracks, as a tune or its matches. */
export const tuneTracks = tracks

/** The mix's routes. A save works as on the server: an old revision gets 409. */
function mixRoutes(server: MockServer): Routes {
  const line = (sent: S['MixTuneUpdateDto']): S['MixTuneDto'] => {
    const track = tracks.find((t) => t.id === sent.trackId)
    return tune(sent.start, { ...(sent.id ? { id: sent.id } : {}), track, title: track?.title ?? sent.title, artist: sent.artist, maybe: sent.maybe, over: sent.over,
      matches: (sent.matches ?? []).map((id) => tracks.find((t) => t.id === id)!) })
  }
  const changed = { status: 409 }
  return [
    ['GET', new RegExp(`^/api/albums/${mixAlbum.id}$`), () => ({ json: mixAlbum })],
    ['GET', /^\/api\/mixes$/, () => ({ json: { mixes: server.mix ? [{ trackId: mixTrack.id, state: server.mix.state }] : [], suggested: server.mix || server.offerHidden ? [] : [mixTrack.id], inMixes: server.offerHidden && !server.mix ? [] : [mixTrack.id] } satisfies S['MixListDto'] })],
    ['PUT', /^\/api\/mixes\/tracks$/, (_, body) => {
      const { trackIds, isMix } = body as S['MixMarkDto']
      server.mixes = isMix ? [...server.mixes, mixTrack] : server.mixes.filter((t) => !trackIds.includes(t.id))
      server.offerHidden = !isMix
      return { json: { changed: trackIds, more: [] } satisfies S['MixMarkedDto'] }
    }],
    ['GET', /^\/api\/mixes\/tracks$/, () => ({ json: { total: server.mixes.length, tracks: server.mixes } satisfies S['MixPageDto'] })],
    ['GET', /^\/api\/mixes\/([^/]+)$/, () => server.mix ? { json: server.mix } : { status: 404 }],
    ['POST', /^\/api\/mixes$/, () => { server.mix = server.removedMix ?? mixOf([], { state: 'Searching' }); return { status: 202 } }],
    ['POST', /^\/api\/mixes\/([^/]+)\/find$/, () => { server.mix = { ...server.mix!, state: 'Searching' }; return { status: 202 } }],
    ['POST', /^\/api\/mixes\/([^/]+)\/offer$/, () => { server.offerHidden = false; return { status: 204 } }],
    ['DELETE', /^\/api\/mixes\/([^/]+)$/, () => {
      if (server.mix) server.removedMix = server.mix
      else server.offerHidden = true
      server.mix = null
      return { status: 204 }
    }],
    ['PUT', /^\/api\/mixes\/([^/]+)\/tunes$/, (_, body) => {
      const update = body as S['MixTunesUpdateDto']
      server.saves.push(update)
      if (!server.mix || update.revision !== server.mix.revision) return changed
      server.mix = { ...server.mix, state: 'Ready', revision: server.mix.revision + 1, edited: true, tunes: (update.tunes ?? []).map(line) }
      return { json: server.mix }
    }],
    // One line for each line of the text: the minute and the name.
    ['POST', /^\/api\/mixes\/([^/]+)\/import$/, (_, body) => {
      const read = ((body as S['MixTextDto']).text ?? '').split('\n').map((l) => l.match(/^(\d+):(\d+) (.*)$/)).filter((m) => m !== null)
      const left = ((body as S['MixTextDto']).text ?? '').split('\n').filter((l) => l.trim() && !/^\d+:\d+ /.test(l)).length
      return { json: { tunes: read.map((m) => tune(Number(m[1]) * 60 + Number(m[2]), { title: m[3], track: tracks.find((t) => t.title === m[3]) })), withoutTime: left } satisfies S['MixImportDto'] }
    }],
    ['GET', /^\/api\/mixes\/([^/]+)\/text$/, () => ({ json: { text: '00:00 Tidal Lines - Low Tide 1\n05:00 ID - ID' } satisfies S['MixTextDto'] })],
  ]
}

// MARK: routes

type Answer = { json: unknown; status?: number } | { status: number }
type Routes = [method: string, path: RegExp, answer: (m: RegExpMatchArray, body: unknown, url: URL) => Answer][]
const routes: Routes = [
  ['GET', /^\/api\/search$/, (_, __, url) => ({ json: search(url) })],
  ['GET', /^\/api\/tracks\/page$/, (_, __, url) => {
    // The key filter and the seed as the server does; it doesn't sort by sound here
    const keys = url.searchParams.getAll('keys')
    const list = trackList(url.searchParams.get('find') ?? '')
      .filter((t) => (!keys.length || keys.includes(t.key?.camelot ?? '')) && t.id !== url.searchParams.get('seed'))
    const offset = Number(url.searchParams.get('offset') ?? 0)
    return { json: { total: list.length, tracks: list.slice(offset, offset + Number(url.searchParams.get('limit') ?? 200)) } satisfies S['TrackPageDto'] }
  }],
  ['GET', /^\/api\/tracks\/shuffle$/, (_, __, url) => ({ json: shuffle(url) })],
  ['GET', /^\/api\/albums\/all$/, () => ({ json: simple })],
  ['GET', /^\/api\/albums\/recently-added$/, () => ({ json: simple })],
  ['GET', /^\/api\/albums\/([^/]+)\/recommendations$/, () => ({ json: [] })],
  ['GET', /^\/api\/artists\/([^/]+)$/, () => ({ json: { ...artist, releases: simple, featuredIn: [], remixerIn: [], inCompilation: [] } satisfies S['ArtistDto'] })],
  ['GET', /^\/api\/history\/albums\/most-played$/, () => ({ json: [] })],
  ['GET', /^\/api\/history\/artists\/([^/]+)\/tracks$/, () => ({ json: { data: [], totalCount: 0, availableRecords: 0 } })],
  // Settings (admin). /api/sound-analysis and /api/music-folders are in userRoutes, from the MockServer.
  ['GET', /^\/api\/history\/recommendations\/albums$/, () => ({ json: [] })],
  ['GET', /^\/api\/recommendations\/excluded-tracks$/, () => ({ json: [] })],
  ['GET', /^\/api\/tracks\/([^/]+)\/recommendations$/, () => ({ json: [] })],
  ['GET', /^\/api\/stream\/tracks\/([^/]+)$/, (m, _, url) => ({ json: { ...streamFor(m[1]), start: Number(url.searchParams.get('start') ?? 0) } })],
  ['GET', /^\/api\/Devices$/, () => ({ json: [] })],
  ['GET', /^\/api\/Version$/, () => ({ json: serverVersion })],
  ['POST', /^\/api\/history\/plays$/, () => ({ status: 204 })],
  ['PUT', /^\/api\/history\/plays\/[^/]+$/, () => ({ status: 204 })],
]

/** A folder's scan as api/music-folders answers it, for server.folders. */
export function scanOf(libraryId: string, scan: Partial<S['ScanJobProgress']>): S['ScanJobProgress'] {
  return {
    requestId: `${libraryId.slice(0, -4)}5ca9`, libraryId, libraryName: 'music', expectedTracks: 0, tracksAdded: 0,
    tracksUpdated: 0, tracksDeleted: 0, tracksSkipped: 0, embeddingsCompleted: 0, filesFound: 0, trigger: 'LibraryAdded',
    phase: 'Waiting', startedAt: '2026-12-10T12:00:00Z', completedAt: null, isFailed: false, ...scan,
  }
}

/** The playlist routes, over this page's own playlist (add appends at the end, as the server does). */
function playlistRoutes(): Routes {
  const p = newPlaylist()
  let deleted = false
  const found = (id: string) => id === p.id && !deleted
  return [
    ['GET', /^\/api\/playlists$/, () => ({ json: deleted ? [] : [summary(p)] })],
    ['DELETE', /^\/api\/playlists\/([^/]+)$/, (m) => {
      if (!found(m[1])) return { status: 404 }
      deleted = true
      return { status: 204 }
    }],
    ['GET', /^\/api\/playlists\/([^/]+)\/recommendations$/, () => ({ json: [] })],
    ['GET', /^\/api\/playlists\/([^/]+)$/, (m) => found(m[1]) ? { json: p } : { status: 404 }],
    ['POST', /^\/api\/playlists\/([^/]+)\/tracks$/, (m, body) => {
      if (!found(m[1])) return { status: 404 }
      const { trackIds, position } = body as S['AddPlaylistTracksRequest']
      const at = position ?? p.tracks.length
      p.tracks.splice(at, 0, ...trackIds.map((id) => entry(id, at)))
      p.tracks.forEach((t, i) => { t.position = i })
      return { json: settle(p) }
    }],
    ['PUT', /^\/api\/playlists\/([^/]+)\/tracks\/([^/]+)\/position$/, (m, body) => {
      const from = p.tracks.findIndex((t) => t.id === m[2])
      if (!found(m[1]) || from < 0) return { status: 404 }
      p.tracks.splice((body as S['SetPlaylistTrackPositionRequest']).position, 0, ...p.tracks.splice(from, 1))
      p.tracks.forEach((t, i) => { t.position = i })
      return { json: settle(p) }
    }],
    ['DELETE', /^\/api\/playlists\/([^/]+)\/tracks\/([^/]+)$/, (m) => {
      if (!found(m[1])) return { status: 404 }
      p.tracks = p.tracks.filter((t) => t.id !== m[2])
      return { json: settle(p) }
    }],
  ]
}

export const lastFmPage = 'https://www.last.fm/api/auth/?api_key=k&token=t'

const missing = 'That folder doesn\'t exist on the server.'

/** An added folder as the server answers it: its scan waits. With gpuOffer the server holds it. */
function newFolder(f: S['AddMusicFolderRequest'], held: boolean, i: number): S['MusicFolderDto'] {
  const id = `00000000-0000-4000-8000-${String(i).padStart(12, '0')}`
  return {
    id, path: f.path, trackCount: 0, lastScan: '0001-01-01T00:00:00', albumsWithoutName: f.albumsWithoutName ?? 'FolderName',
    removing: false, scanHeld: held, pendingScan: held ? undefined : scanOf(id, { phase: 'Waiting' }),
  }
}

/** A shared album's visitor finds its tracks by number (no ids of the library's), on the 4 s stream. */
function sharedRoutes(server: MockServer): Routes {
  const working = () => server.links.filter((l) => !server.disabled.has(l.id))
  const gone = { status: 404, json: { error: 'This shared album is no longer available.' } }
  const linkOf = (token: string) => working().find((l) => l.token === token)
  return [
    ['GET', /^\/api\/shared-links$/, () => ({ json: working() })],
    ['POST', /^\/api\/shared-links$/, (_, body) => {
      const { albumId, ...settings } = body as S['CreateSharedLinkRequest']
      const n = server.links.length + 1
      const link: S['SharedLinkDto'] = { ...linkSettings(settings), id: `00000000-0000-4000-8000-00000000055${n}`, token: `token-${n}`, album: simple.find((a) => a.id === albumId)! }
      server.links = [link, ...server.links]
      return { json: link }
    }],
    ['PUT', /^\/api\/shared-links\/([^/]+)$/, (m, body) => {
      server.links = server.links.map((l) => l.id === m[1] ? { ...l, ...linkSettings(body as S['ChangeSharedLinkRequest']) } : l)
      return { json: server.links.find((l) => l.id === m[1]) }
    }],
    ['DELETE', /^\/api\/shared-links\/([^/]+)$/, (m) => { server.disabled.add(m[1]); return { status: 204 } }],
    ['POST', /^\/api\/shared-links\/([^/]+)\/restore$/, (m) => { server.disabled.delete(m[1]); return { status: 204 } }],
    ['GET', /^\/api\/shared\/([^/]+)$/, (m) => {
      const link = linkOf(m[1])
      const a = albums.find((x) => x.id === link?.album.id)
      if (!link || !a) return gone
      return { json: {
        name: a.name, artists: a.artists.map((x) => x.name), type: a.type, releaseYear: a.releaseYear, downloads: link.downloads,
        tracks: a.tracks.map((t) => ({
          key: `key-${t.trackNumber}`, title: t.title, durationInSeconds: 4, trackNumber: t.trackNumber, discNumber: 1, artists: [{ name: artist.name, role: 'Main' }], genre: genre.name, format: t.format,
        })),
      } satisfies S['SharedAlbumDto'] }
    }],
    ['GET', /^\/api\/shared\/([^/]+)\/tracks\/[^/]+\/stream$/, (m) => linkOf(m[1]) ? { json: { link: stream.link, container: stream.container, codec: stream.codec, start: 0 } satisfies S['SharedStreamDto'] } : gone],
  ]
}
const linkSettings = ({ downloads, days }: S['ChangeSharedLinkRequest']) =>
  ({ downloads, days, endsAt: days ? new Date(Date.now() + days * 86_400_000).toISOString() : null })

/** Favourite albums and the session, per page, so a test can change them and see the change on another page. */
function userRoutes(server: MockServer): Routes {
  const favourites = new Set<string>()
  let signedIn = true
  const favourite = (a: S['AlbumDto']) => ({ ...a, favorited: favourites.has(a.id) })
  return [
    ['GET', /^\/api\/Auth\/me$/, () => ({ json: { ...user, role: server.role } })],
    ['GET', /^\/api\/sound-analysis$/, () => ({ json: server.analysis })],
    // A new user's empty library: no albums until a test fills it.
    ['GET', /^\/api\/albums\/(all|recently-added)$/, () => ({ json: server.empty ? [] : simple })],
    // The folder goes to admins only, as on the server.
    ['GET', /^\/api\/tracks\/([^/]+)\/file-info$/, (m) => {
      const file = server.files.get(m[1]) ?? { fileName: `${tracksById.get(m[1])?.title}.m4a`, sizeInBytes: 250_000, folder: '/music' }
      return { json: { ...file, folder: server.role === 'Admin' ? file.folder : null } satisfies S['TrackFileInfoDto'] }
    }],
    // Analyse again: the album's tracks from 1 to 15 minutes (Low Tide 2 only).
    ['POST', /^\/api\/tracks\/([^/]+)\/analyse$/, (m) => { server.analysed.push(m[1]); return { json: { tracks: 1 } satisfies S['AnalysisQueuedDto'] } }],
    ['POST', /^\/api\/albums\/([^/]+)\/analyse$/, (m) => {
      server.analysed.push(m[1])
      const count = albums.find((a) => a.id === m[1])?.tracks?.filter((t) => t.durationInSeconds >= 60).length ?? 0
      return { json: { tracks: count } satisfies S['AnalysisQueuedDto'] }
    }],
    ['GET', /^\/api\/Auth\/status$/, () => ({ json: { ...status, isAuthenticated: signedIn && !server.setup, requiresSetup: server.setup, localSignInAvailable: server.local } })],
    ['POST', /^\/api\/Auth\/register$/, () => ({ json: { deviceId: '00000000-0000-4000-8000-0000000000d1', user } satisfies S['LoginResponse'] })],
    ['GET', /^\/api\/Onboarding\/system-info$/, () => ({ json: { cpuCores: 4, maxConcurrentInstances: 2, os: server.os } satisfies S['SystemInfoDto'] })],
    // The wizard: the server's folders, a count that ends at the second request, and the batch call.
    ['GET', /^\/api\/Onboarding\/root-directories$/, () => ({ json: server.disk[''] })],
    ['GET', /^\/api\/Onboarding\/list-directories$/, (_, __, url) => {
      const list = server.disk[url.searchParams.get('path') ?? '']
      if (typeof list === 'string') return { status: 400, json: { error: list } }
      return list ? { json: list } : { status: 404, json: { error: missing } }
    }],
    ['GET', /^\/api\/music-folders\/count$/, (_, __, url) => {
      const path = url.searchParams.get('path') ?? ''
      server.counted.push(path)
      const done = !server.counting && server.counted.filter((p) => p === path).length > 1
      return { json: { path, found: done ? 4009 : 3165, done, error: server.countErrors[path] ?? null } satisfies S['FolderCount'] }
    }],
    ['POST', /^\/api\/music-folders\/batch$/, (_, body) => {
      const { folders } = body as S['AddMusicFoldersRequest']
      server.batches.push(folders)
      if (server.problems.length) return { status: 400, json: { error: 'No folder was added.', data: server.problems } satisfies S['FolderProblemListApiError'] }
      const added = folders.map((f, i) => newFolder(f, server.gpuOffer, server.folders.length + i))
      server.folders = [...server.folders, ...added]
      if (server.gpuOffer) server.gpu = { ...server.gpu, heldScans: server.gpu.heldScans + added.length }
      return { status: 201, json: { folders: added, gpuOffer: server.gpuOffer ? { downloadBytes: server.gpu.downloadBytes } : undefined } satisfies S['MusicFoldersAddedDto'] }
    }],
    ['PATCH', /^\/api\/music-folders\/([^/]+)$/, (m, body) => {
      server.changes.push(body as S['ChangeMusicFolderRequest'])
      const folder = server.folders.find((f) => f.id === m[1])
      if (!folder) return { status: 404, json: { error: 'Coral doesn’t have this music folder.' } }
      const changed: S['MusicFolderDto'] = { ...folder, ...(body as S['ChangeMusicFolderRequest']), pendingScan: scanOf(folder.id, { phase: 'Waiting', trigger: 'Manual' }) }
      server.folders = server.folders.map((f) => f.id === changed.id ? changed : f)
      return { json: changed }
    }],
    ['GET', /^\/api\/music-folders\/([^/]+)\/removal$/, () => ({ json: server.removal })],
    // The folder reads removing until the test takes it out of server.folders.
    ['DELETE', /^\/api\/music-folders\/([^/]+)$/, (m) => {
      if (!server.folders.some((f) => f.id === m[1])) return { status: 404, json: { error: 'Coral doesn’t have this music folder.' } }
      server.folders = server.folders.map((f) => f.id === m[1] ? { ...f, removing: true } : f)
      return { status: 202 }
    }],
    ['GET', /^\/api\/music-folders$/, () => ({ json: server.folders })],
    // Last.fm: server.lastFm is the status. The page the user allows Coral on is lastFmPage.
    ['GET', /^\/api\/integrations\/lastfm$/, () => ({ json: server.lastFm })],
    ['POST', /^\/api\/integrations\/lastfm\/connect$/, () => {
      if (server.lastFmAway) return { status: 424, json: { error: 'Couldn’t reach Last.fm. Try again.' } }
      server.lastFm = { ...server.lastFm, state: 'Waiting' }
      return { json: { url: lastFmPage } }
    }],
    ['POST', /^\/api\/integrations\/lastfm\/recent-plays$/, (_, body) => {
      server.lastFmAnswers.push((body as S['LastFmRecentPlaysRequest']).send)
      server.lastFm = { ...server.lastFm, recentPlays: null }
      return { status: 204 }
    }],
    ['DELETE', /^\/api\/integrations\/lastfm$/, () => { server.lastFm = { state: 'NotConnected', recentDays: 14 }; return { status: 204 } }],
    // The NVIDIA GPU files: server.gpu is the status; server.gpuCalls lists the actions in order.
    ['GET', /^\/api\/gpu$/, () => ({ json: server.gpu })],
    ['POST', /^\/api\/gpu\/download$/, () => {
      server.gpuCalls.push('download')
      server.gpu = { ...server.gpu, state: 'Downloading', download: { item: 'cuBLAS', index: 3, count: 5, doneBytes: 352_000_000, totalBytes: 838_952_932 } }
      return { status: 202 }
    }],
    ['POST', /^\/api\/gpu\/cancel$/, () => { server.gpuCalls.push('cancel'); server.gpu = { ...server.gpu, state: 'Available', download: null, heldScans: 0 }; return { status: 204 } }],
    ['POST', /^\/api\/gpu\/offer\/decline$/, () => { server.gpuCalls.push('decline'); server.gpu = { ...server.gpu, heldScans: 0 }; return { status: 204 } }],
    ['POST', /^\/api\/gpu\/restart$/, () => { server.gpuCalls.push('restart'); return { status: 202 } }],
    ['DELETE', /^\/api\/gpu$/, () => { server.gpuCalls.push('remove'); server.gpu = { ...server.gpu, state: 'Available', heldScans: 0 }; return { status: 204 } }],
    ['POST', /^\/api\/Auth\/logout$/, () => { signedIn = false; return { status: 204 } }],
    ['POST', /^\/api\/Auth\/login$/, () => { signedIn = true; return { json: { deviceId: '00000000-0000-4000-8000-0000000000d1', user } satisfies S['LoginResponse'] } }],
    ['POST', /^\/api\/Auth\/local$/, () => {
      server.localCalls++
      if (server.localRefusal) return { status: server.localRefusal }
      signedIn = true
      return { json: { deviceId: '00000000-0000-4000-8000-0000000000d1', user } satisfies S['LoginResponse'] }
    }],
    ['GET', /^\/api\/albums\/([0-9a-f-]{36})$/, (m) => {
      const a = albums.find((x) => x.id === m[1])
      return a ? { json: favourite(a) } : { status: 404 }
    }],
    // The artist's releases with their tracks, newest first, as the server pages them.
    ['GET', /^\/api\/artists\/([^/]+)\/discography$/, (_, __, url) => {
      const list = [...albums].reverse().map(favourite)
      const offset = Number(url.searchParams.get('offset') ?? 0)
      const data = list.slice(offset, offset + Number(url.searchParams.get('limit') ?? 20))
      return { json: { data, totalRecords: list.length, resultCount: data.length, availableRecords: Math.max(0, list.length - offset - data.length) } satisfies S['AlbumDtoPaginatedQuery'] }
    }],
    ['GET', /^\/api\/favorites\/albums$/, () => ({ json: simple.filter((a) => favourites.has(a.id)).map((a) => ({ ...a, favorited: true })) })],
    ['POST', /^\/api\/favorites\/albums\/([^/]+)$/, (m) => { favourites.add(m[1]); return { status: 204 } }],
    ['DELETE', /^\/api\/favorites\/albums\/([^/]+)$/, (m) => { favourites.delete(m[1]); return { status: 204 } }],
    ['GET', /^\/api\/favorites\/tracks$/, () => ({ json: { ...newPlaylist(), id: '00000000-0000-4000-8000-0000000000c2', name: 'Favourites', tracks: [], trackCount: 0 } })],
    ['GET', /^\/api\/favorites\/artists$/, () => ({ json: [] })],
    ['GET', /^\/api\/favorites\/summary$/, () => ({ json: { tracks: 0, albums: favourites.size, artists: 0 } satisfies S['FavoritesSummaryDto'] })],
  ]
}

/** A sound analysis status: `analysed` of the tracks done, `remaining` waiting (analysing while any wait). */
export function analysisStatus(analysed: number, remaining: number, more: Partial<S['SoundAnalysisStatusDto']> = {}): S['SoundAnalysisStatusDto'] {
  return {
    totalTracks: analysed + remaining, analysedTracks: analysed, failedTracks: 0, remainingTracks: remaining,
    analysing: remaining > 0, secondsLeft: null, maxConcurrentInstances: 2, cpuCores: 4, ...more,
  }
}

/** The GPU files' status in a state, with the pinned Linux files. */
export function gpuStatus(state: S['GpuStateDto'], more: Partial<S['GpuStatusDto']> = {}): S['GpuStatusDto'] {
  const nvidia = 'developer.download.nvidia.com'
  const files: S['GpuFileDto'][] = [
    { title: 'ONNX Runtime GPU', does: 'Runs the analysis models on the GPU.', owner: 'Microsoft', source: 'nuget.org', bytes: 245_984_223 },
    { title: 'CUDA Runtime', does: 'Lets programs use the GPU.', owner: 'NVIDIA', source: nvidia, bytes: 1_487_960 },
    { title: 'cuBLAS', does: 'Does the maths for the models.', owner: 'NVIDIA', source: nvidia, bytes: 838_952_932 },
    { title: 'cuRAND', does: 'Makes random numbers for the models.', owner: 'NVIDIA', source: nvidia, bytes: 86_175_028 },
    { title: 'cuDNN', does: 'Runs the layers of the models.', owner: 'NVIDIA', source: nvidia, bytes: 842_109_024 },
  ]
  return {
    state, gpu: state === 'None' ? null : 'NVIDIA GeForce RTX 3080', minDriver: '580', downloadBytes: 2_014_709_167,
    files, download: null, reason: null, heldScans: 0, builtIn: false, ...more,
  }
}

/** A request a test holds back (until `release`) or fails once, and how many came. */
type Hold = { re: RegExp; query?: string; count: number; release: () => void; held: Promise<void> | null; fail: number; times: number }

/**
 * The test's handle on the mocked server: `hold(path)` keeps the next answers for a path back until released and
 * counts the requests; `fail(path, status, times)` answers the next ones with an error. `setup` makes the server
 * ask for first-run setup; `folders` are its music folders; `empty` gives no albums. `role` is the signed-in user's; `analysed` lists the
 * tracks and albums asked to be analysed again.
 */
export class MockServer {
  holds: Hold[] = []
  setup = false
  /** The server lets this device in without a password. */
  local = false
  /** How POST /api/Auth/local fails (403: refused), or 0. localCalls counts them all. */
  localRefusal = 0
  localCalls = 0
  folders: S['MusicFolderDto'][] = []
  /** The server's folders: '' lists the drives. A text is why a folder can't be opened. */
  disk: Record<string, string[] | string> = {
    '': ['/'], '/': ['/music', '/root', '/srv'], '/music': ['/music/big', '/music/new'], '/music/big': [], '/music/new': [], '/srv': ['/srv/Music'],
    '/srv/Music': [], '/root': 'Coral can’t open this folder.',
  }
  os: S['OperatingSystem'] = 'Linux'
  /** The counts asked for, in order. `counting` keeps them from ending. */
  counted: string[] = []
  /** What GET /api/music-folders/{id}/removal answers. */
  removal: S['FolderRemoval'] = { tracks: 596, albums: 31 }
  counting = false
  countErrors: Record<string, string> = {}
  /** The batch calls (Done), and the problems the next ones answer. */
  batches: S['AddMusicFolderRequest'][][] = []
  problems: S['FolderProblem'][] = []
  /** What "Music folder" saved. */
  changes: S['ChangeMusicFolderRequest'][] = []
  role: S['UserRole'] = 'Admin'
  /** The links to albums. One in `disabled` stops for its visitors, and Undo takes it out. */
  links: S['SharedLinkDto'][] = []
  disabled = new Set<string>()
  analysed: string[] = []
  /** Track details' file-info by track id. Any other track answers an M4A file named after it. */
  files = new Map<string, S['TrackFileInfoDto']>()
  /** No albums yet (a new user's Coral), until a test sets it back. */
  empty = false
  /** Sound analysis: up to date unless a test sets another status (analysisStatus). */
  analysis: S['SoundAnalysisStatusDto'] = analysisStatus(9, 0)
  /** The GPU files' status: no NVIDIA GPU unless a test sets one (gpuStatus). */
  lastFm: S['LastFmDto'] = { state: 'Unavailable', recentDays: 14 }
  lastFmAway = false
  lastFmAnswers: boolean[] = []
  gpu: S['GpuStatusDto'] = gpuStatus('None')
  /** Adding music folders answers gpuOffer. */
  gpuOffer = false
  /**
   * Gapless fixtures whose playlist is still growing: it shows this many segments and no EXT-X-ENDLIST.
   * Delete the entry to show all of it, ended.
   */
  growing = new Map<GaplessName, number>()
  /** The same for the stream every other track plays: 2 s a segment. 0: all of it is there. */
  streamGrows = 0
  gpuCalls: string[] = []
  /** The mix's tracklist (mixOf). Null: a long track the album offers to make one for. */
  mix: S['MixDto'] | null = null
  removedMix: S['MixDto'] | null = null
  offerHidden = false
  /** The Mixes page, longest first. */
  mixes: S['TrackDto'][] = []
  /** The saves of tracklists, in order. */
  saves: S['MixTunesUpdateDto'][] = []
  private add(re: RegExp) {
    const h: Hold = { re, count: 0, release: () => {}, held: null, fail: 0, times: 0 }
    this.holds.push(h)
    return h
  }
  /** `query`: only the requests whose ?query= is this (one search text). */
  hold(re: RegExp, query?: string) {
    const h = this.add(re)
    h.query = query
    h.held = new Promise<void>((done) => { h.release = done })
    return { requests: () => h.count, release: () => h.release() }
  }
  /** Counts the requests for a path, and lets them through. */
  count(re: RegExp) {
    const h = this.add(re)
    return () => h.count
  }
  fail(re: RegExp, status = 500, times = 1) {
    const h = this.add(re)
    h.fail = status
    h.times = times
  }
  /** Waits while a held path is held; the status to fail with, or 0. */
  async gate(method: string, path: string, query: string | null = null) {
    if (method !== 'GET') return 0
    for (const h of this.holds.filter((x) => x.re.test(path) && (x.query === undefined || x.query === query))) {
      h.count++
      if (h.fail) {
        if (--h.times <= 0) this.holds.splice(this.holds.indexOf(h), 1)
        return h.fail
      }
      if (h.held) await h.held
    }
    return 0
  }
}

async function answer(route: Route, unmocked: string[], own: Routes, server: MockServer) {
  const req = route.request()
  const url = new URL(req.url())
  const path = url.pathname
  const failed = await server.gate(req.method(), path, url.searchParams.get('query'))
  if (failed) return route.fulfill({ status: failed, json: { error: 'Something went wrong.' } })
  for (const [method, re, fn] of [...own, ...routes]) {
    const m = req.method() === method ? path.match(re) : null
    if (!m) continue
    const a = fn(m, req.postDataJSON(), url)
    return 'json' in a ? route.fulfill({ json: a.json, status: a.status }) : route.fulfill({ status: a.status })
  }
  unmocked.push(`${req.method()} ${path}`)
  return route.fulfill({ status: 404, json: { error: 'Not mocked' } })
}

/** A playlist that still grows: its first `shown` segments, and no end tag. */
function growingPlaylist(text: string, shown: number) {
  const lines = text.split('\n').filter((l) => l !== '#EXT-X-ENDLIST').map((l) => l.replace('PLAYLIST-TYPE:VOD', 'PLAYLIST-TYPE:EVENT'))
  const out: string[] = []
  let segments = 0
  for (let i = 0; i < lines.length; i++) {
    if (lines[i].startsWith('#EXTINF')) {
      if (segments++ >= shown) break
      out.push(lines[i], lines[++i])
    } else out.push(lines[i])
  }
  return out.join('\n') + '\n'
}

/** Routes /api to the fake library and serves the HLS fixture. */
async function mock(page: Page, unmocked: string[], server: MockServer) {
  // URL tests on the path: a glob like **/api/** would also catch Vite's /src/api/ modules.
  const own = [...mixRoutes(server), ...userRoutes(server), ...sharedRoutes(server), ...playlistRoutes()]
  await page.route((u) => u.pathname.startsWith('/api/'), (r) => answer(r, unmocked, own, server))
  await page.route((u) => u.pathname.startsWith('/e2e-stream/'), async (r) => {
    const path = new URL(r.request().url()).pathname
    const failed = await server.gate('GET', path)
    if (failed) return r.fulfill({ status: failed })
    const name = path.split('/').pop() ?? ''
    const type = name.endsWith('.m3u8') ? 'application/vnd.apple.mpegurl' : 'video/mp4'
    const body = await readFile(join(streamDir, name))
    await r.fulfill({ body: name.endsWith('.m3u8') && server.streamGrows ? growingPlaylist(body.toString(), server.streamGrows) : body, contentType: type })
  })
  // The gapless fixtures: /e2e-gapless/<track>/<file>, and /e2e-gapless/<track>.flac (the reference).
  await page.route((u) => u.pathname.startsWith('/e2e-gapless/'), async (r) => {
    const path = new URL(r.request().url()).pathname
    const failed = await server.gate('GET', path)
    if (failed) return r.fulfill({ status: failed })
    const rel = path.slice('/e2e-gapless/'.length)
    if (!/^(\w+\/)?[\w.]+$/.test(rel)) return r.fulfill({ status: 404 })
    const track = rel.split('/')[0] as GaplessName
    let body: Buffer | string = await readFile(join(gaplessDir, rel))
    const shown = server.growing.get(track)
    if (rel.endsWith('.m3u8') && shown !== undefined) body = growingPlaylist(body.toString(), shown)
    const type = rel.endsWith('.m3u8') ? 'application/vnd.apple.mpegurl' : rel.endsWith('.flac') ? 'audio/flac' : 'audio/mp4'
    await r.fulfill({ body, contentType: type, headers: { 'Cache-Control': 'no-cache, no-store' } })
  })
}

/**
 * `page` with the mocked API (unless CORAL_E2E=coral). Every API call that has no mock answers 404 and is listed
 * at the end of the test, so a missing mock is easy to spot. `errors` collects the page's console errors.
 */
export const test = base.extend<{ errors: string[]; server: MockServer }>({
  // eslint-disable-next-line no-empty-pattern
  server: async ({}, provide) => provide(new MockServer()),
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
  page: async ({ page, server }, provide, info) => {
    const unmocked: string[] = []
    // Play on (/hubs) is cut off in both modes: on the real server it would join this page to other runs' sessions
    // of the same user, and the page would mirror their player.
    await page.route((u) => u.pathname.startsWith('/hubs/'), (r) => r.abort())
    if (!real) await mock(page, unmocked, server)
    await provide(page)
    if (unmocked.length) {
      const list = [...new Set(unmocked)].join(', ')
      info.annotations.push({ type: 'unmocked', description: list })
      console.info(`[e2e] ${info.title}: no mock for ${list}`)
    }
  },
})

export { expect } from '@playwright/test'

/** Opens the wizard in Settings › Music folders and puts folders on its list. */
export async function pickFolders(page: Page, ...paths: string[]) {
  await page.goto('/settings/folders')
  await page.getByRole('button', { name: 'Add a music folder' }).click()
  const wizard = page.getByRole('dialog', { name: 'Add your music' })
  for (const path of paths) {
    await wizard.getByRole('textbox', { name: 'Folder' }).fill(path)
    await wizard.getByRole('button', { name: 'Add', exact: true }).click()
  }
  return wizard
}
