/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import type { components } from '../src/api/schema.d.ts'
import { albums, expect, gaplessTracks, real, test } from './mock-api.ts'

// Play history (docs/plans/370-coral-web-report-how-long-each-play-last.md): each play is logged with its own id
// when its audio starts (POST api/history/plays), and reports the seconds heard (PUT api/history/plays/{id}).
// The mocked stream is 4 s long, so the times here are small; the unit tests (plays.test.ts) check the sums.

type Track = components['schemas']['SimpleTrackDto']
type Sent = { method: 'POST' | 'PUT'; id: string; trackId?: string; seconds?: number; status?: number }

/** Records every play request the page sends, with the server's answer. */
function watchPlays(page: Page) {
  const sent: Sent[] = []
  const byRequest = new Map<unknown, Sent>()
  page.on('request', (r) => {
    const path = new URL(r.url()).pathname
    if (!path.startsWith('/api/history/plays')) return
    const body = r.postDataJSON() as { id?: string; trackId?: string; listenedSeconds?: number }
    const s: Sent = r.method() === 'POST'
      ? { method: 'POST', id: body.id ?? '', trackId: body.trackId }
      : { method: 'PUT', id: path.split('/').pop() ?? '', seconds: body.listenedSeconds }
    sent.push(s)
    byRequest.set(r, s)
  })
  page.on('response', (r) => { const s = byRequest.get(r.request()); if (s) s.status = r.status() })
  return {
    sent,
    posts: () => sent.filter((s) => s.method === 'POST'),
    /** The last seconds reported for a play. */
    seconds: (id: string) => sent.filter((s) => s.method === 'PUT' && s.id === id).at(-1)?.seconds,
  }
}

/** Calls the engine the app uses (the same module, so the same store and audio element). */
async function engine(page: Page, f: string, ...args: unknown[]) {
  await page.evaluate(async ([name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    m[name](...(a))
  }, [f, args] as const)
}

/**
 * Waits in the page until the audio element reaches `seconds`, then calls the engine at once, so the time heard
 * doesn't depend on how fast the test talks to the page. Returns the element's time at the call.
 */
async function engineAt(page: Page, seconds: number, f: string, ...args: unknown[]) {
  return page.evaluate(async ([at, name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    const audio = (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio
    await new Promise<void>((done) => {
      const check = () => (audio.currentTime >= at ? done() : requestAnimationFrame(check))
      check()
    })
    const t = audio.currentTime
    m[name](...(a))
    return t
  }, [seconds, f, args] as const)
}

const audioTime = (page: Page) => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.currentTime)
const paused = (page: Page) => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.paused)

/** Sets a player atom through the app's store. */
async function setAtom(page: Page, module: string, name: string, value: unknown) {
  await page.evaluate(async ([m, n, v]) => {
    const atoms = await import(m) as Record<string, unknown>
    ;(window as unknown as { __coral: { store: { set: (a: unknown, v: unknown) => void } } }).__coral.store.set(atoms[n], v)
  }, [module, name, value] as const)
}

/** Two tracks: the fake library's, or the first real album with two (CORAL_E2E=coral). */
async function twoTracks(page: Page): Promise<Track[]> {
  if (!real) return albums[0].tracks.slice(0, 2).map((t) => ({ ...t, durationInSeconds: 200 }))
  // The page signs in by itself after it loads.
  await expect.poll(() => page.evaluate(async () => (await fetch('/api/albums/all')).ok)).toBe(true)
  return page.evaluate(async () => {
    const all = await (await fetch('/api/albums/all')).json() as { id: string }[]
    for (const a of all) {
      const album = await (await fetch(`/api/albums/${a.id}`)).json() as { tracks: Track[] }
      if (album.tracks.length >= 2) return album.tracks.slice(0, 2)
    }
    throw new Error('no album with two tracks')
  })
}

const uuid = /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/

async function open(page: Page) {
  await page.goto('/')
  await engine(page, 'setVolume', 0.2)
}

test('a play is logged when it starts, and a pause reports the seconds heard', { tag: '@firefox' }, async ({ page }) => {
  const plays = watchPlays(page)
  await open(page)
  const [t] = await twoTracks(page)
  await engine(page, 'playTracks', [t], 0)
  await expect.poll(() => plays.posts().length).toBe(1)
  const { id, trackId } = plays.posts()[0]
  expect(id).toMatch(uuid)
  expect(trackId).toBe(t.id)
  await engineAt(page, 1.3, 'pause')
  await expect.poll(() => plays.seconds(id)).toBe(1)
  await engineAt(page, 0, 'play')
  // Paused, then played on: the next report is the total.
  await engineAt(page, 3.1, 'pause')
  await expect.poll(() => plays.seconds(id)).toBe(3)
  await expect.poll(() => plays.sent.map((s) => s.status)).toEqual(plays.sent.map(() => 204))
})

test('the play is reported when it reaches half the track, while it plays', async ({ page }) => {
  test.skip(real, 'uses the 4 s mocked track')
  const plays = watchPlays(page)
  await open(page)
  await engine(page, 'playTracks', [albums[0].tracks[0]], 0)
  await expect.poll(() => plays.posts().length).toBe(1)
  const { id } = plays.posts()[0]
  // 2 while it plays, then 4 when it ends: the end alone would send only 4.
  await expect.poll(() => plays.sent.filter((x) => x.method === 'PUT' && x.id === id).map((x) => x.seconds), { timeout: 10_000 }).toEqual([2, 4])
})

test('seeks: a seek forward adds nothing, a seek back adds the time heard again', { tag: '@firefox' }, async ({ page }) => {
  const plays = watchPlays(page)
  await open(page)
  const [t] = await twoTracks(page)
  await engine(page, 'playTracks', [t], 0)
  await expect.poll(() => plays.posts().length).toBe(1)
  const { id } = plays.posts()[0]
  // Each seek can lose the time since the last timeupdate, up to 0.25 s: 3.8 leaves room for both
  await engineAt(page, 1.75, 'seek', 0)
  await expect.poll(() => audioTime(page)).toBeLessThan(1)
  await engineAt(page, 1.75, 'seek', 3)
  await expect.poll(() => audioTime(page)).toBeGreaterThanOrEqual(3)
  await engineAt(page, 3.3, 'pause')
  // 1.75 + 1.75 + 0.3 heard, at the position 3.3.
  await expect.poll(() => plays.seconds(id)).toBe(3)
})

test('a skip after 3 seconds reports 3, and the next track is a new play', async ({ page }) => {
  const plays = watchPlays(page)
  await open(page)
  const tracks = await twoTracks(page)
  await engine(page, 'playTracks', tracks, 0)
  await expect.poll(() => plays.posts().length).toBe(1)
  const first = plays.posts()[0].id
  await engineAt(page, 3.1, 'next')
  await expect.poll(() => plays.seconds(first)).toBe(3)
  await expect.poll(() => plays.posts().length).toBe(2)
  const second = plays.posts()[1]
  expect(second.trackId).toBe(tracks[1].id)
  expect(second.id).toMatch(uuid)
  expect(second.id).not.toBe(first)
})

test('the same track twice in a row: two plays, each reports at its end', async ({ page }) => {
  test.skip(real, 'plays the 4 s mocked stream to its end')
  const plays = watchPlays(page)
  await open(page)
  const t = albums[0].tracks[0]
  await engine(page, 'playTracks', [t, t], 0)
  await expect.poll(() => plays.posts().length, { timeout: 15_000 }).toBe(2)
  const [a, b] = plays.posts()
  expect(a.trackId).toBe(t.id)
  expect(b.trackId).toBe(t.id)
  expect(a.id).not.toBe(b.id)
  // The stream is 4.04 s.
  await expect.poll(() => plays.seconds(a.id)).toBe(4)
  await expect.poll(() => paused(page), { timeout: 15_000 }).toBe(true)
  await expect.poll(() => plays.seconds(b.id)).toBe(4)
})

test('repeat one: each time round is a new play', async ({ page }) => {
  test.skip(real, 'plays the 4 s mocked stream to its end')
  const plays = watchPlays(page)
  await open(page)
  await setAtom(page, '/src/state/atoms.ts', 'repeatAtom', 'one')
  const t = albums[0].tracks[0]
  await engine(page, 'playTracks', [t], 0)
  await expect.poll(() => plays.posts().length, { timeout: 15_000 }).toBe(3)
  await engine(page, 'pause')
  const ids = plays.posts().map((p) => p.id)
  expect(new Set(ids).size).toBe(3)
  expect(plays.posts().every((p) => p.trackId === t.id)).toBe(true)
  expect(plays.seconds(ids[0])).toBe(4)
  expect(plays.seconds(ids[1])).toBe(4)
})

test('a gapless run: one play per track as heard', async ({ page }) => {
  test.skip(real, 'plays the mocked lossless fixtures')
  const plays = watchPlays(page)
  await open(page)
  const run = [gaplessTracks.t1, gaplessTracks.t2, gaplessTracks.t3]
  await engine(page, 'playTracks', run, 0)
  await expect.poll(() => plays.posts().length, { timeout: 15_000 }).toBe(3)
  await expect.poll(() => paused(page), { timeout: 15_000 }).toBe(true)
  const posts = plays.posts()
  expect(posts.map((p) => p.trackId)).toEqual(run.map((t) => t.id))
  expect(new Set(posts.map((p) => p.id)).size).toBe(3)
  // Each track is 2.27 to 2.30 s: the join splits the time between them.
  await expect.poll(() => posts.map((p) => plays.seconds(p.id))).toEqual([2, 2, 2])
})

test('another device takes over: this one reports what it played, a mirror reports nothing', async ({ page }) => {
  const plays = watchPlays(page)
  await open(page)
  const tracks = await twoTracks(page)
  await engine(page, 'playTracks', tracks, 0)
  await expect.poll(() => plays.posts().length).toBe(1)
  const { id } = plays.posts()[0]
  await engineAt(page, 2.2, 'release')
  await expect.poll(() => plays.seconds(id)).toBe(2)
  // Now a mirror: commands go to the hub, no audio plays here and no play is logged.
  await setAtom(page, '/src/state/remote.ts', 'remoteAtom', true)
  const before = plays.sent.length
  await engine(page, 'playTracks', tracks, 1)
  await engine(page, 'next')
  expect(await paused(page)).toBe(true)
  expect(plays.sent.length).toBe(before)
})

test('a failed report is logged and playback goes on', async ({ page }) => {
  test.skip(real, 'plays the 4 s mocked stream to its end')
  const logs: string[] = []
  page.on('console', (m) => logs.push(m.text()))
  await page.route((u) => /^\/api\/history\/plays\/[^/]+$/.test(u.pathname), (r) => r.fulfill({ status: 500, json: { error: 'Something went wrong.' } }))
  const plays = watchPlays(page)
  await open(page)
  const tracks = albums[0].tracks.slice(0, 2)
  await engine(page, 'playTracks', tracks, 0)
  // The threshold (2 s) report fails; the track plays to its end and the next one starts.
  await expect.poll(() => plays.sent.some((s) => s.method === 'PUT' && s.status === 500)).toBe(true)
  await expect.poll(() => plays.posts().map((p) => p.trackId), { timeout: 15_000 }).toEqual(tracks.map((t) => t.id))
  await expect.poll(() => audioTime(page)).toBeGreaterThan(0.5)
  expect(logs.some((l) => l.startsWith('[player] Play time report failed'))).toBe(true)
})
