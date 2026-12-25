/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { compare, compareAround, find, finishCapture, reference, startCapture, type Comparison } from './capture.ts'
import { albums, expect, gaplessTracks, real, test, type GaplessName } from './mock-api.ts'

// Gapless playback of lossless tracks (docs/plans/368-coral-web-gapless-playback-for-lossless.md): the fixtures are
// one recording cut in 3 FLAC tracks (e2e/fixtures/make-gapless.sh). The player's output is recorded sample by
// sample and compared with the tracks joined: no missing, extra or silent samples at a join.

test.skip(real, 'plays the mocked fixtures')


/** Calls the engine the app uses (the same module, so the same store and audio element). */
async function engine(page: Page, f: string, ...args: unknown[]) {
  await page.evaluate(async ([name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    m[name](...(a))
  }, [f, args] as const)
}

async function openPlayer(page: Page) {
  await page.goto('/')
  await startCapture(page)
  await engine(page, 'setVolume', 1)
}

const play = (page: Page, names: GaplessName[]) => engine(page, 'playTracks', names.map((n) => gaplessTracks[n]), 0)

const state = (page: Page) => page.evaluate(() => (window as unknown as { __coral: { gapless: () => unknown } }).__coral.gapless()) as Promise<{
  entries: { title: string; key: string; offset: number; end: number | null; appended: number[]; segments: number; ended: boolean }[]
  buffered: [number, number][]
  ended: boolean
} | null>

function report(name: string, c: Comparison) {
  console.info(`[gapless] ${name}: compared ${c.compared}/${c.expected} samples from ${c.from}, max diff ${c.maxDiff}, first bad ${c.firstBad}. Joins ${c.joins.map((j) => `@${j.at} shift ${j.shift} silence ${j.silence} diff ${j.maxDiff}`).join(', ')}`)
}

function expectExact(c: Comparison) {
  expect(c.firstBad).toBe(-1)
  expect(c.maxDiff).toBeLessThanOrEqual(1)
  expect(c.compared).toBe(c.expected)
  for (const j of c.joins) expect(j).toMatchObject({ shift: 0 })
}

/**
 * Records every change of the current track: its title, the element's time when it changed, and where the new track
 * starts (the gapless run's offset); and the largest position shown for each title.
 */
async function watchTracks(page: Page) {
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const w = window as unknown as {
      __coral: { audio: HTMLAudioElement; store: { get: (a: unknown) => unknown; sub: (a: unknown, f: () => void) => void }; gapless: () => { entries: { offset: number }[] } | null }
      __tracks: { changes: { title: string; time: number; offset: number | null }[]; maxPosition: Record<string, number> }
    }
    const { store, audio } = w.__coral
    const title = () => (store.get(atoms.currentAtom) as { track: { title: string } } | null)?.track.title ?? ''
    w.__tracks = { changes: [], maxPosition: {} }
    store.sub(atoms.currentAtom, () => {
      w.__tracks.changes.push({ title: title(), time: audio.currentTime, offset: w.__coral.gapless()?.entries[0]?.offset ?? null })
    })
    store.sub(atoms.positionAtom, () => {
      const t = title()
      w.__tracks.maxPosition[t] = Math.max(w.__tracks.maxPosition[t] ?? 0, store.get(atoms.positionAtom) as number)
    })
  })
}
const tracksSeen = (page: Page) => page.evaluate(() => (window as unknown as { __tracks: { changes: { title: string; time: number; offset: number | null }[]; maxPosition: Record<string, number> } }).__tracks)

/** Reads a player atom through the app's store. */
const atom = (page: Page, name: string) => page.evaluate(async (n) => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  return (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral.store.get(atoms[n])
}, name)
const currentTitle = (page: Page) => atom(page, 'currentAtom').then((c) => (c as { track: { title: string } } | null)?.track.title)

test('three FLAC tracks play without a gap', { tag: '@firefox' }, async ({ page }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  await watchTracks(page)
  await play(page, ['t1', 't2', 't3'])
  const c = compare(await finishCapture(page), refs)
  report('t1+t2+t3', c)
  expectExact(c)
  expect(c.joins).toHaveLength(2)
  // The current track changes when the next one is heard (the element reaches its offset), not when it's appended;
  // the position shown never passes a track's length.
  const seen = await tracksSeen(page)
  const changes = seen.changes.filter((x) => x.offset !== null && x.offset > 0)
  expect(changes.map((x) => x.title)).toEqual(['Gapless t2', 'Gapless t3'])
  for (const x of changes) {
    expect(x.time).toBeGreaterThanOrEqual(x.offset!)
    expect(x.time - x.offset!).toBeLessThan(0.3)
  }
  for (const n of ['t1', 't2', 't3'] as const) {
    expect(seen.maxPosition[`Gapless ${n}`]).toBeLessThanOrEqual(gaplessTracks[n].durationInSeconds)
  }
})

test('a seek close to the end, then the transition', { tag: '@firefox' }, async ({ page, server }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  // t1's last segment waits until after the seek: the seek lands where nothing has loaded yet.
  const last = server.hold(/\/e2e-gapless\/t1\/playlist2\.m4s$/)
  await play(page, ['t1', 't2', 't3'])
  await expect.poll(() => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.currentTime)).toBeGreaterThan(0)
  await expect.poll(() => last.requests()).toBe(1)
  await engine(page, 'seek', gaplessTracks.t1.durationInSeconds - 0.3)
  last.release()
  const around = compareAround(await finishCapture(page), refs, 1)
  console.info('[gapless] seek then t1→t2:', JSON.stringify(around))
  // The 0.3 s before the join and everything after it, sample for sample.
  expect(around.before).toBeGreaterThanOrEqual(Math.floor(0.25 * 44100))
  expect(around.after).toBe(around.expectedAfter)
})

test('the next track changed after it was appended', async ({ page }) => {
  await openPlayer(page)
  const [t1, t3] = await Promise.all([reference(page, 't1'), reference(page, 't3')])
  await play(page, ['t1', 't2', 't3'])
  await expect.poll(async () => (await state(page))?.entries.find((e) => e.title === 'Gapless t2')?.appended.length ?? 0).toBeGreaterThan(0)
  const t2Key = (await state(page))!.entries.find((e) => e.title === 'Gapless t2')!.key
  // t3 plays next and t2 goes: t1, t3, t3. t2's audio is never heard.
  await engine(page, 'addToQueue', [gaplessTracks.t3], true)
  await engine(page, 'removeFromQueue', t2Key)
  const c = compare(await finishCapture(page), [t1, t3, t3])
  report('t1+t3+t3 after a queue edit', c)
  expectExact(c)
})

test('a playlist that is still growing', async ({ page, server }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  server.growing.set('t1', 2)
  await play(page, ['t1', 't2', 't3'])
  await expect.poll(async () => (await state(page))?.entries[0]?.appended).toEqual([0, 1])
  // t1 isn't complete: its playlist hasn't ended, so t2 waits.
  const s = (await state(page))!
  expect(s.entries).toHaveLength(1)
  expect(s.entries[0].ended).toBe(false)
  server.growing.delete('t1')
  const c = compare(await finishCapture(page), refs)
  report('t1 (growing)+t2+t3', c)
  expectExact(c)
})

test('a seek past what a growing playlist has made', async ({ page, server }) => {
  await openPlayer(page)
  server.growing.set('t1', 1)
  await play(page, ['t1', 't2'])
  await expect.poll(async () => (await state(page))?.entries[0]?.appended).toEqual([0])
  await engine(page, 'seek', 2.15)
  // Nothing there yet: the player waits.
  await expect.poll(() => atom(page, 'bufferingAtom')).toBe(true)
  server.growing.delete('t1')
  // Then it plays from there, on into t2.
  await expect.poll(() => currentTitle(page), { timeout: 10_000 }).toBe('Gapless t2')
  await expect.poll(() => atom(page, 'bufferingAtom')).toBe(false)
})

test('a failed append (quota) is tried again', async ({ page, server }) => {
  // The 6th append (t2's first segment) and the first one the test arms later fail with a real QuotaExceededError.
  await page.addInitScript(() => {
    const w = window as unknown as { __quota: { n: number; armed: boolean; thrown: number } }
    w.__quota = { n: 0, armed: false, thrown: 0 }
    // eslint-disable-next-line @typescript-eslint/unbound-method
    const append = SourceBuffer.prototype.appendBuffer
    SourceBuffer.prototype.appendBuffer = function (data: BufferSource) {
      if (++w.__quota.n === 6 || w.__quota.armed) {
        w.__quota.armed = false
        w.__quota.thrown++
        throw new DOMException('The quota has been exceeded.', 'QuotaExceededError')
      }
      append.call(this, data)
    }
  })
  const logs: string[] = []
  page.on('console', (m) => { if (m.text().startsWith('[gapless]')) logs.push(m.text()) })
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  // t3 grows, so its last segments are appended late, once there is played audio to remove.
  server.growing.set('t3', 1)
  await play(page, ['t1', 't2', 't3'])
  // Armed in the page, at the moment t2 passes 0.8 s, however long the page takes to get there.
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const w = window as unknown as { __coral: { store: { get: (a: unknown) => unknown } }; __quota: { armed: boolean } }
    const { store } = w.__coral
    const heard = () => (store.get(atoms.currentAtom) as { track: { title: string } } | null)?.track.title === 'Gapless t2' && (store.get(atoms.positionAtom) as number) > 0.8
    while (!heard()) await new Promise((r) => setTimeout(r, 20))
    w.__quota.armed = true
  })
  server.growing.delete('t3')
  const c = compare(await finishCapture(page), refs)
  report('t1+t2+t3 with 2 quota errors', c)
  expectExact(c)
  expect(await page.evaluate(() => (window as unknown as { __quota: { thrown: number } }).__quota.thrown)).toBe(2)
  expect(logs.filter((l) => l.includes('quota exceeded'))).toHaveLength(2)
  expect(logs.some((l) => l.includes('removing played audio'))).toBe(true)
})

test('a change to another sample rate and bit depth plays on', { tag: '@firefox' }, async ({ page }) => {
  await openPlayer(page)
  const [t1, t3] = await Promise.all([reference(page, 't1'), reference(page, 't3')])
  await play(page, ['t1', 'hr', 't3'])
  const cap = await finishCapture(page)
  // 48 kHz plays resampled to 44.1 kHz here, so only the 44.1 kHz parts compare sample for sample.
  const a = find(cap, t1)
  expect(a).toBeGreaterThanOrEqual(0)
  const t1Exact = compareAround(cap, [t1], 0)
  expect(t1Exact.after).toBe(t1.length)
  const b = find(cap, t3, a + t1.length)
  expect(b).toBeGreaterThan(a + t1.length)
  const t3Exact = compareAround(cap, [t3], 0)
  expect(t3Exact.after).toBe(t3.length)
  // The hr track's span in the recording against its length at 44.1 kHz: positive is silence added at its joins.
  const hrAt44 = (gaplessTracks.hr.durationInSeconds) * 44100
  const extra = b - (a + t1.length) - hrAt44
  let lead = 0
  while (cap[a + t1.length + lead] === 0) lead++
  let tail = 0
  while (cap[b - 1 - tail] === 0) tail++
  console.info(`[gapless] t1→hr→t3: hr spans ${b - (a + t1.length)} samples, ${hrAt44.toFixed(1)} expected (${(extra / 44.1).toFixed(2)} ms extra); silence ${lead} after t1, ${tail} before t3`)
  expect(Math.abs(extra)).toBeLessThan(0.25 * 44100)
  expect(await currentTitle(page)).toBe('Gapless t3')
})

test('lossless, then lossy, then lossless', { tag: '@firefox' }, async ({ page }) => {
  await openPlayer(page)
  const aac = albums[0].tracks[0]
  await engine(page, 'playTracks', [gaplessTracks.t1, aac, gaplessTracks.t2], 0)
  await expect.poll(() => currentTitle(page), { timeout: 10_000 }).toBe(aac.title)
  // The lossy track plays with hls.js, the lossless ones on the gapless path.
  expect(await page.evaluate(() => { const c = (window as unknown as { __coral: { hls: () => unknown; gapless: () => unknown } }).__coral; return [!!c.hls(), !!c.gapless()] })).toEqual([true, false])
  await expect.poll(() => currentTitle(page), { timeout: 15_000 }).toBe('Gapless t2')
  await expect.poll(() => page.evaluate(() => { const c = (window as unknown as { __coral: { hls: () => unknown; gapless: () => unknown } }).__coral; return [!!c.hls(), !!c.gapless()] })).toEqual([false, true])
  await expect.poll(() => atom(page, 'positionAtom')).toBeGreaterThan(0.5)
})

test('repeat one and repeat all stay in one run', async ({ page }) => {
  await openPlayer(page)
  await watchTracks(page)
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    ;(window as unknown as { __coral: { store: { set: (a: unknown, v: unknown) => void } } }).__coral.store.set(atoms.repeatAtom, 'one')
  })
  await play(page, ['t1', 't2'])
  const audioSrc = () => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.src)
  await expect.poll(audioSrc).not.toBe('')
  const src = await audioSrc()
  // t1 again, appended after itself: the same entry, the same MediaSource.
  await expect.poll(async () => (await state(page))?.entries.map((e) => e.title).slice(0, 2)).toEqual(['Gapless t1', 'Gapless t1'])
  await expect.poll(async () => (await tracksSeen(page)).changes.filter((x) => (x.offset ?? 0) > 0).length, { timeout: 10_000 }).toBe(0)
  await expect.poll(async () => (await state(page))!.entries[0].offset, { timeout: 10_000 }).toBeGreaterThan(2)
  expect(await currentTitle(page)).toBe('Gapless t1')
  // Repeat all: t2 next, then t1 again after it.
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    ;(window as unknown as { __coral: { store: { set: (a: unknown, v: unknown) => void } } }).__coral.store.set(atoms.repeatAtom, 'all')
  })
  await expect.poll(() => currentTitle(page), { timeout: 10_000 }).toBe('Gapless t2')
  await expect.poll(async () => (await state(page))?.entries.map((e) => e.title).slice(0, 2), { timeout: 10_000 }).toEqual(['Gapless t2', 'Gapless t1'])
  await expect.poll(() => currentTitle(page), { timeout: 10_000 }).toBe('Gapless t1')
  expect(await audioSrc()).toBe(src)
})

test('Play on: taking over part-way into a lossless track', async ({ page }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2'] as const).map((n) => reference(page, n)))
  await page.evaluate(async (tracks) => {
    const m = await import('/src/player/engine.ts') as unknown as {
      item: (t: unknown) => unknown
      takeOver: (q: unknown[], i: number, interlude: null, at: number, play: boolean, order: null) => void
    }
    m.takeOver(tracks.map((t) => m.item(t)), 0, null, 1.5, true, null)
  }, [gaplessTracks.t1, gaplessTracks.t2])
  await expect.poll(() => atom(page, 'positionAtom')).toBeGreaterThan(1.5)
  const around = compareAround(await finishCapture(page), refs, 1)
  console.info('[gapless] take-over at 1.5 s, t1→t2:', JSON.stringify(around))
  // From 1.5 s in: what's left of t1 (0.8 s), then all of t2.
  expect(around.before).toBeGreaterThanOrEqual(Math.floor(0.75 * 44100))
  expect(around.before).toBeLessThanOrEqual(Math.ceil(0.81 * 44100))
  expect(around.after).toBe(around.expectedAfter)
})

test('a small buffer budget: loads as it plays, removes played audio, and ends', async ({ page }) => {
  await openPlayer(page)
  // 2 s ahead (one or two segments), and played audio goes after 1 s. A removal after endOfStream() opens the stream again,
  // and it must end again.
  await page.evaluate(async () => {
    const m = await import('/src/player/gapless.ts') as unknown as { limits: { aheadBytes: number; minAheadSeconds: number; keepBehind: number } }
    m.limits.aheadBytes = 40_000
    m.limits.minAheadSeconds = 2
    m.limits.keepBehind = 1
  })
  const logs: string[] = []
  page.on('console', (m) => { if (m.text().startsWith('[gapless]')) logs.push(m.text()) })
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  await play(page, ['t1', 't2', 't3'])
  const c = compare(await finishCapture(page), refs)
  report('t1+t2+t3 with a small budget', c)
  expectExact(c)
  await expect.poll(() => atom(page, 'pausedAtom')).toBe(true)
  expect(logs.some((l) => l.includes('removing played audio'))).toBe(true)
})

test('a failed fetch is tried again, and after 3 tries the track can’t play', async ({ page, server }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2'] as const).map((n) => reference(page, n)))
  // A server error, then the segment comes 500 ms later (inside the 1 s already buffered): the output is still exact.
  server.fail(/^\/e2e-gapless\/t1\/playlist1\.m4s$/, 500, 1)
  await play(page, ['t1', 't2'])
  const c = compare(await finishCapture(page), refs)
  report('t1+t2 after a failed fetch', c)
  expectExact(c)
  // 4 in a row (the first try and 3 more): the current track can't play.
  server.fail(/^\/e2e-gapless\/t1\/playlist0\.m4s$/, 500, 4)
  await play(page, ['t1', 't2'])
  await expect.poll(() => atom(page, 'cantPlayAtom'), { timeout: 10_000 }).toBe(true)
})

test('a next track that fails leaves the playing one alone', async ({ page, server }) => {
  await openPlayer(page)
  await watchTracks(page)
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const w = window as unknown as { __coral: { store: { get: (a: unknown) => unknown; sub: (a: unknown, f: () => void) => void } }; __cantPlay: string[] }
    w.__cantPlay = []
    w.__coral.store.sub(atoms.cantPlayAtom, () => {
      const c = w.__coral.store.get(atoms.currentAtom) as { track: { title: string } } | null
      if (w.__coral.store.get(atoms.cantPlayAtom)) w.__cantPlay.push(c?.track.title ?? '')
    })
  })
  // t2's second segment fails 4 times. t1 plays to its end, and t2 still plays.
  server.fail(/^\/e2e-gapless\/t2\/playlist1\.m4s$/, 500, 4)
  await play(page, ['t1', 't2'])
  await expect.poll(() => currentTitle(page), { timeout: 15_000 }).toBe('Gapless t2')
  // The largest position t2 showed: at the end of the queue the player stops and the position goes back to 0, so
  // a poll of the position itself can miss the short time it is past 1.5 s.
  await expect.poll(async () => (await tracksSeen(page)).maxPosition['Gapless t2'] ?? 0, { timeout: 10_000 }).toBeGreaterThan(1.5)
  expect(await page.evaluate(() => (window as unknown as { __cantPlay: string[] }).__cantPlay)).toEqual([])
  const seen = await tracksSeen(page)
  expect(seen.maxPosition['Gapless t1']).toBeGreaterThan(gaplessTracks.t1.durationInSeconds - 0.3)
})

test('a seek back into audio that was removed loads it again', { tag: '@firefox' }, async ({ page }) => {
  await openPlayer(page)
  // Played audio goes 1.5 s behind the playhead: part-way through a 1 s segment.
  await page.evaluate(async () => {
    const m = await import('/src/player/gapless.ts') as unknown as { limits: { keepBehind: number } }
    m.limits.keepBehind = 1.5
  })
  const refs = await Promise.all((['t2', 't3'] as const).map((n) => reference(page, n)))
  await play(page, ['t1', 't2', 't3'])
  // 2 s into t2, 1.5 s behind is 0.5 s into t2's first segment. Seek to t2's start (as Previous does), checked on
  // every frame so it happens before t3. From the element's own time: the position shown moves about 4 times a second.
  await page.evaluate(async () => {
    const engine = await import('/src/player/engine.ts') as unknown as { seek: (s: number) => void }
    const { audio, gapless } = (window as unknown as {
      __coral: { audio: HTMLAudioElement; gapless: () => { entries: { title: string; offset: number }[] } | null }
    }).__coral
    await new Promise<void>((done) => {
      const check = () => {
        const playing = gapless()?.entries[0]
        if (playing?.title === 'Gapless t2' && audio.currentTime - playing.offset > 2) {
          engine.seek(0)
          done()
        } else requestAnimationFrame(check)
      }
      check()
    })
  })
  // All of t2 again from its start, then t3, sample for sample. Only from t2's second start on: until the seek lands,
  // Firefox plays what it has decoded, which can reach into t3.
  const cap = await finishCapture(page)
  const again = find(cap, refs[0], find(cap, refs[0]) + 1)
  expect(again, 't2 plays again').toBeGreaterThan(0)
  const around = compareAround(cap.subarray(again), refs, 1)
  console.info('[gapless] seek back to t2’s start, t2→t3:', JSON.stringify(around))
  expect(around.before).toBe(refs[0].length)
  expect(around.after).toBe(around.expectedAfter)
})

test('a queue edit before the playing track keeps the appended next one', async ({ page, server }) => {
  await openPlayer(page)
  const logs: string[] = []
  page.on('console', (m) => { if (m.text().startsWith('[gapless]')) logs.push(m.text()) })
  const refs = await Promise.all((['t1', 't2'] as const).map((n) => reference(page, n)))
  const t2Links = server.count(new RegExp(`^/api/stream/tracks/${gaplessTracks.t2.id}$`))
  // hr, then t1 (playing), then t2.
  await engine(page, 'playTracks', [gaplessTracks.hr, gaplessTracks.t1, gaplessTracks.t2], 1)
  await expect.poll(async () => (await state(page))?.entries.find((e) => e.title === 'Gapless t2')?.appended.length ?? 0).toBe(3)
  const links = t2Links()
  // Removing hr sets the queue, then the index: t2 stays next all along, so it stays appended.
  const hr = ((await atom(page, 'queueAtom')) as { key: string }[])[0].key
  await engine(page, 'removeFromQueue', hr)
  // Moving across the playing entry and inserting before it set the queue first too.
  await engine(page, 'insertInQueue', [gaplessTracks.hr], 0)
  await engine(page, 'moveInQueue', 0, 2)
  const c = compare(await finishCapture(page), refs)
  report('t1+t2 with edits before the playing track', c)
  expectExact(c)
  expect(logs.filter((l) => l.includes('The next track changed'))).toEqual([])
  expect(t2Links()).toBe(links)
})

test('new links that work don’t add up', async ({ page, server }) => {
  await openPlayer(page)
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const w = window as unknown as { __coral: { store: { get: (a: unknown) => unknown; sub: (a: unknown, f: () => void) => void } }; __cantPlay: number }
    w.__cantPlay = 0
    w.__coral.store.sub(atoms.cantPlayAtom, () => { if (w.__coral.store.get(atoms.cantPlayAtom)) w.__cantPlay++ })
  })
  const refs = await Promise.all((['t1', 't2'] as const).map((n) => reference(page, n)))
  // 4 separate 404s on t1 (a segment, the init segment, then two more segments), each fixed by a new link.
  for (const f of ['playlist0.m4s', 'init.mp4', 'playlist1.m4s', 'playlist2.m4s']) {
    server.fail(new RegExp(`^/e2e-gapless/t1/${f.replace('.', '\\.')}$`), 404, 1)
  }
  const t1Links = server.count(new RegExp(`^/api/stream/tracks/${gaplessTracks.t1.id}$`))
  await play(page, ['t1', 't2'])
  const c = compare(await finishCapture(page), refs)
  report('t1+t2 after 4 new links', c)
  expectExact(c)
  expect(t1Links()).toBe(5)
  expect(await page.evaluate(() => (window as unknown as { __cantPlay: number }).__cantPlay)).toBe(0)
})


/** `long`: 16 s in 1 s segments. Its third segment ends, and its fourth starts, at this time. */
const segmentEdge = 3.030204

for (const [name, places, quota] of [
  ['to a segment’s edge', [segmentEdge], false],
  ['into the middle of a segment', [3.5], false],
  ['twice', [5.4, segmentEdge], false],
  ['with the browser’s buffer full', [segmentEdge], true],
] as const) {
  test(`a jump far forward, then back ${name}, plays on without a gap`, async ({ page }) => {
    await page.addInitScript(() => {
      const w = window as unknown as { __quota: { armed: boolean; thrown: number } }
      w.__quota = { armed: false, thrown: 0 }
      // eslint-disable-next-line @typescript-eslint/unbound-method
      const append = SourceBuffer.prototype.appendBuffer
      SourceBuffer.prototype.appendBuffer = function (data: BufferSource) {
        if (w.__quota.armed) {
          w.__quota.armed = false
          w.__quota.thrown++
          throw new DOMException('The quota has been exceeded.', 'QuotaExceededError')
        }
        append.call(this, data)
      }
    })
    const logs: string[] = []
    page.on('console', (m) => { if (m.text().startsWith('[gapless]')) logs.push(m.text()) })
    await openPlayer(page)
    // About 3 segments ahead, and played audio goes after 1 s: like 8 MB in an hour-long mix.
    await page.evaluate(async () => {
      const m = await import('/src/player/gapless.ts') as unknown as { limits: { aheadBytes: number; minAheadSeconds: number; keepBehind: number } }
      m.limits.aheadBytes = 60_000
      m.limits.minAheadSeconds = 2
      m.limits.keepBehind = 1
    })
    const ref = await reference(page, 'long')
    await play(page, ['long'])
    await expect.poll(() => atom(page, 'positionAtom')).toBeGreaterThan(0)
    const forward = 10.2
    for (const back of places) {
      await engine(page, 'seek', forward)
      // It plays there, and its budget is loaded.
      await expect.poll(() => atom(page, 'positionAtom')).toBeGreaterThan(forward + 0.3)
      await expect.poll(async () => (await state(page))!.entries[0].appended.filter((s) => s >= 10).length).toBeGreaterThanOrEqual(3)
      await page.evaluate((q) => { (window as unknown as { __quota: { armed: boolean } }).__quota.armed = q }, quota)
      await engine(page, 'seek', back)
      await expect.poll(() => atom(page, 'positionAtom')).toBeLessThan(forward)
      // Longer than a segment.
      await expect.poll(() => atom(page, 'positionAtom')).toBeGreaterThan(back + 1.2)
    }
    // From the last place to the end, sample for sample: 12 segments, also over the ones loaded for the jump forward.
    const at = Math.round((places[places.length - 1] + 0.1) * 44100)
    const around = compareAround(await finishCapture(page), [ref.subarray(0, at), ref.subarray(at)], 1)
    console.info(`[gapless] forward, then back ${name}:`, JSON.stringify(around))
    expect(around.before).toBeGreaterThanOrEqual(Math.floor(0.09 * 44100))
    expect(around.after).toBe(around.expectedAfter)
    expect(logs.some((l) => l.includes('making room'))).toBe(true)
    expect(await page.evaluate(() => (window as unknown as { __quota: { thrown: number } }).__quota.thrown)).toBe(quota ? 1 : 0)
  })
}
