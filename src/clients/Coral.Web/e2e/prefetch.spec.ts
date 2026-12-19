/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { compare, finishCapture, reference, startCapture } from './capture.ts'
import { albums, expect, gaplessTracks, mp3Track, real, test } from './mock-api.ts'

// The next 2 tracks' stream links are asked for early, with the same request as playback, so the server prepares
// them (docs/plans/368-coral-web-gapless-playback-for-lossless.md). The answers aren't kept: a track asks again when it plays.

test.skip(real, 'counts requests to the mocked API')

type Track = { id: string; title: string }

/** Every GET /api/stream/tracks/{id}: the track, its query and when it was sent. */
function watchStreams(page: Page) {
  const list: { id: string; query: string; at: number }[] = []
  page.on('request', (r) => {
    const u = new URL(r.url())
    const m = /^\/api\/stream\/tracks\/([^/]+)$/.exec(u.pathname)
    if (m) list.push({ id: m[1], query: u.search, at: Date.now() })
  })
  return {
    list,
    count: (t: Track) => list.filter((x) => x.id === t.id).length,
    queries: (t: Track) => list.filter((x) => x.id === t.id).map((x) => x.query),
  }
}

async function engine(page: Page, f: string, ...args: unknown[]) {
  await page.evaluate(async ([name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    m[name](...a)
  }, [f, args] as const)
}

const atom = (page: Page, name: string) => page.evaluate(async (n) => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  return (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral.store.get(atoms[n])
}, name)
const setAtom = (page: Page, name: string, value: unknown) => page.evaluate(async ([n, v]) => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  ;(window as unknown as { __coral: { store: { set: (a: unknown, v: unknown) => void } } }).__coral.store.set(atoms[n], v)
}, [name, value] as const)
const currentTitle = (page: Page) => atom(page, 'currentAtom').then((c) => (c as { track: Track } | null)?.track.title)

/** The next 2 entries' tracks, as the queue, index and repeat all say. */
async function nextTwo(page: Page) {
  const queue = (await atom(page, 'queueAtom')) as { key: string; track: Track }[]
  const index = (await atom(page, 'indexAtom')) as number
  const all = (await atom(page, 'repeatAtom')) === 'all'
  return [1, 2].map((d) => (all ? queue[(index + d) % queue.length] : queue[index + d])).filter(Boolean).map((i) => i.track)
}

async function open(page: Page) {
  await page.goto('/')
  await page.waitForFunction(() => 'audio' in ((window as unknown as { __coral?: object }).__coral ?? {}))
  await engine(page, 'setVolume', 1)
}

const playing = (page: Page) => expect.poll(() => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.currentTime), { timeout: 10_000 }).toBeGreaterThan(0)

test('the next tracks wait until the current one plays', async ({ page, server }) => {
  const streams = watchStreams(page)
  await open(page)
  const [t1, t2, t3] = [gaplessTracks.t1, gaplessTracks.t2, gaplessTracks.t3]
  await page.evaluate(() => {
    const w = window as unknown as { __coral: { audio: HTMLAudioElement }; __playingAt: number }
    w.__coral.audio.addEventListener('playing', () => { w.__playingAt ??= Date.now() })
  })
  // The current track's own request is held: nothing for the next tracks may go out meanwhile.
  const own = server.hold(new RegExp(`^/api/stream/tracks/${t1.id}$`))
  await engine(page, 'playTracks', [t1, t2, t3], 0)
  await expect.poll(() => own.requests()).toBe(1)
  const releasedAt = Date.now()
  own.release()
  // t2 twice: early, and again when it joins the gapless run.
  await expect.poll(() => streams.count(t2) > 0 && streams.count(t3) > 0).toBe(true)
  const playingAt = (await page.evaluate(() => (window as unknown as { __playingAt: number }).__playingAt))
  for (const r of streams.list.filter((x) => x.id !== t1.id)) {
    expect(r.at).toBeGreaterThanOrEqual(releasedAt)
    expect(r.at).toBeGreaterThanOrEqual(playingAt)
  }
})

test('after a track change, the new next tracks wait for the new current one', async ({ page, server }) => {
  const streams = watchStreams(page)
  await open(page)
  const [a, b, c, d] = [...albums[0].tracks, albums[1].tracks[0]]
  await engine(page, 'playTracks', [a, b, c, d], 0)
  await playing(page)
  await expect.poll(() => [streams.count(b), streams.count(c)]).toEqual([1, 1])
  // b becomes the current track; its own request is held. d (new in the pair) waits for it.
  const own = server.hold(new RegExp(`^/api/stream/tracks/${b.id}$`))
  await engine(page, 'next')
  await expect.poll(() => own.requests()).toBe(1)
  const releasedAt = Date.now()
  own.release()
  await expect.poll(() => streams.count(d)).toBe(1)
  expect(streams.list.find((x) => x.id === d.id)!.at).toBeGreaterThanOrEqual(releasedAt)
})

test('the next 2 are asked for with the same request as playback', async ({ page }) => {
  const streams = watchStreams(page)
  await open(page)
  // AAC at 256 kbps for lossless sources: the lossless track's requests carry quality=aac:256.
  await setAtom(page, 'streamQualityAtom', '256')
  const aac = albums[0].tracks[0]
  const lossless = gaplessTracks.t1
  const later = albums[0].tracks[1]
  await engine(page, 'playTracks', [aac, mp3Track, lossless, later], 0)
  await playing(page)
  await expect.poll(() => [streams.count(mp3Track), streams.count(lossless)]).toEqual([1, 1])
  expect(streams.count(later)).toBe(0)
  // Each plays: it asks for its link again, with the same query.
  for (const t of [mp3Track, lossless]) {
    await engine(page, 'next')
    await expect.poll(() => currentTitle(page)).toBe(t.title)
    await expect.poll(() => streams.count(t)).toBe(2)
    const [early, playback] = streams.queries(t)
    expect(early).toBe(playback)
  }
  expect(streams.queries(mp3Track)[0]).toContain('delivery=hls%3Ats')
  expect(streams.queries(lossless)[0]).toContain('quality=aac%3A256')
})

test('a queue edit or shuffle asks for the new next 2', async ({ page }) => {
  const streams = watchStreams(page)
  await open(page)
  // AAC tracks (hls.js): only playback and the early requests ask for links.
  const tracks = [...albums[0].tracks, ...albums[1].tracks, ...albums[2].tracks]
  await engine(page, 'playTracks', tracks, 0)
  await playing(page)
  // Paused, so the 4 s track doesn't end and move the queue on during the test.
  await engine(page, 'pause')

  /** After a change: the new pair was asked for once more; tracks that stayed in the pair weren't. */
  async function check(before: Track[], change: () => Promise<unknown>) {
    const counts = new Map(tracks.map((t) => [t.id, streams.count(t)]))
    await change()
    const after = await nextTwo(page)
    // By track: the same track queued twice is asked for once.
    const unique = after.filter((t, i) => after.findIndex((x) => x.id === t.id) === i)
    const stayed = unique.filter((t) => before.some((b) => b.id === t.id))
    const added = unique.filter((t) => !stayed.includes(t))
    await expect.poll(() => added.map((t) => streams.count(t) - counts.get(t.id)!)).toEqual(added.map(() => 1))
    expect(stayed.map((t) => streams.count(t) - counts.get(t.id)!)).toEqual(stayed.map(() => 0))
    return after
  }

  let pair = await nextTwo(page)
  await expect.poll(() => pair.map((t) => streams.count(t))).toEqual([1, 1])
  pair = await check(pair, () => engine(page, 'setShuffle', true))
  pair = await check(pair, () => engine(page, 'addToQueue', [albums[2].tracks[0]], true))
  const queue = (await atom(page, 'queueAtom')) as { key: string }[]
  pair = await check(pair, () => engine(page, 'removeFromQueue', queue[1].key))
  pair = await check(pair, () => engine(page, 'moveInQueue', 5, 1))
  // Repeat all at the end of the queue: the first tracks come next.
  await setAtom(page, 'repeatAtom', 'all')
  const last = ((await atom(page, 'queueAtom')) as unknown[]).length - 1
  pair = await check(pair, async () => {
    await engine(page, 'playIndex', last)
    await playing(page)
    await engine(page, 'pause')
  })
  const queue2 = (await atom(page, 'queueAtom')) as { track: Track }[]
  expect(pair.map((t) => t.id)).toEqual([queue2[0].track.id, queue2[1].track.id])
})

test('a gone stream gets a new link (gapless path)', async ({ page, server }) => {
  const streams = watchStreams(page)
  await open(page)
  await startCapture(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  // The server forgot t2's job (a restart): its second segment answers 404 once.
  server.fail(/^\/e2e-gapless\/t2\/playlist1\.m4s$/, 404, 1)
  const [t1, t2, t3] = [gaplessTracks.t1, gaplessTracks.t2, gaplessTracks.t3]
  await engine(page, 'playTracks', [t1, t2, t3], 0)
  const c = compare(await finishCapture(page), refs)
  console.info(`[prefetch] t1+t2+t3 with a new link for t2: max diff ${c.maxDiff}, joins ${c.joins.map((j) => `shift ${j.shift}`).join(', ')}`)
  expect(c.firstBad).toBe(-1)
  expect(c.compared).toBe(c.expected)
  // Early, when it joined the run, and once more after the 404.
  expect(streams.count(t2)).toBe(3)
})

test('a gone stream gets a new link (hls.js)', async ({ page, server }) => {
  const streams = watchStreams(page)
  await open(page)
  server.fail(/^\/e2e-stream\/playlist\.m3u8$/, 404, 1)
  const aac = albums[0].tracks[0]
  await engine(page, 'playTracks', [aac], 0)
  await playing(page)
  expect(streams.count(aac)).toBe(2)
})
