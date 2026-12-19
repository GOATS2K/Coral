/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { compareAround, finishCapture, startCapture } from './capture.ts'
import { expect, real, test } from './mock-api.ts'

// A real FLAC album from the server `bun dev` proxies to (CORAL_E2E=coral: the coral service in a kiruna box).
// Plays 3 tracks, each seeked to 4 s before its end, and compares the samples around both joins with the album's
// original files (decoded in the browser). Reports the numbers; CI doesn't run it (no server there).

test.skip(!real, 'needs the coral service (CORAL_E2E=coral)')

type Track = { id: string; title: string; durationInSeconds: number; format: { codec?: string | null; sampleRate?: number | null } }

async function engine(page: Page, f: string, ...args: unknown[]) {
  await page.evaluate(async ([name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    m[name](...a)
  }, [f, args] as const)
}
const currentTitle = (page: Page) => page.evaluate(async () => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  const c = (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral.store.get(atoms.currentAtom)
  return (c as { track: Track } | null)?.track.title
})
const position = (page: Page) => page.evaluate(async () => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  return (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral.store.get(atoms.positionAtom) as number
})

/** The first album with 3 or more FLAC tracks at 44.1 kHz (the capture's rate). */
async function album(page: Page) {
  return page.evaluate(async () => {
    const all = await (await fetch('/api/albums/all')).json() as { id: string; name: string }[]
    for (const a of all) {
      const full = await (await fetch(`/api/albums/${a.id}`)).json() as { name: string; tracks: Track[] }
      const t = full.tracks.filter((x) => x.format.codec === 'flac' && x.format.sampleRate === 44100 && x.durationInSeconds > 20)
      if (t.length >= 3) return { name: full.name, tracks: t.slice(0, 3) }
    }
    return null
  })
}

/** The left channel of a track's original file, decoded here: its last and first `seconds`, as 16-bit samples. */
async function ends(page: Page, id: string, seconds: number) {
  const [head, tail] = await page.evaluate(async ([trackId, s]) => {
    const r = await fetch(`/api/stream/tracks/${trackId}/file?delivery=original&quality=original`)
    const buf = await new OfflineAudioContext(1, 1, 44100).decodeAudioData(await r.arrayBuffer())
    const ch = buf.getChannelData(0)
    const n = Math.round(s * 44100)
    const enc = (f: Float32Array) => {
      const out = new Int16Array(f.length)
      for (let i = 0; i < f.length; i++) out[i] = Math.max(-32768, Math.min(32767, Math.round(f[i] * 32768)))
      let str = ''
      const bytes = new Uint8Array(out.buffer)
      for (let k = 0; k < bytes.length; k += 0x8000) str += String.fromCharCode(...bytes.subarray(k, k + 0x8000))
      return btoa(str)
    }
    return [enc(ch.subarray(0, n)), enc(ch.subarray(ch.length - n))]
  }, [id, seconds] as const)
  const dec = (b64: string) => { const b = Buffer.from(b64, 'base64'); return new Int16Array(b.buffer, b.byteOffset, b.byteLength / 2) }
  return { head: dec(head), tail: dec(tail) }
}

test('a real FLAC album plays its joins without a gap', async ({ page }) => {
  test.setTimeout(120_000)
  // Every stream answer: the track and the server job behind its link.
  const jobs: { track: string; job: string }[] = []
  page.on('response', (r) => {
    const m = /\/api\/stream\/tracks\/([^/?]+)$/.exec(new URL(r.url()).pathname)
    if (m && r.ok()) void r.json().then((d: { link: string }) => jobs.push({ track: m[1], job: /hls\/([^/]+)\//.exec(d.link)?.[1] ?? '' }))
  })
  await page.goto('/')
  // Signed in (the page signs in by itself) once Home shows albums.
  await expect(page.locator('.cards .card').first()).toBeVisible({ timeout: 30_000 })
  await page.waitForFunction(() => 'audio' in ((window as unknown as { __coral?: object }).__coral ?? {}))
  const a = await album(page)
  expect(a, 'an album with 3 FLAC tracks at 44.1 kHz').not.toBeNull()
  const [t1, t2, t3] = a!.tracks
  console.info(`[real] ${a!.name}: ${a!.tracks.map((t) => t.title).join(' → ')}`)
  const e1 = await ends(page, t1.id, 6), e2 = await ends(page, t2.id, 6), e3 = await ends(page, t3.id, 6)
  await startCapture(page)
  await engine(page, 'setVolume', 1)
  await engine(page, 'playTracks', a!.tracks, 0)
  await expect.poll(() => position(page), { timeout: 30_000 }).toBeGreaterThan(0.2)
  const src = await page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.src)
  await engine(page, 'seek', t1.durationInSeconds - 4)
  await expect.poll(() => currentTitle(page), { timeout: 30_000 }).toBe(t2.title)
  await expect.poll(() => position(page), { timeout: 30_000 }).toBeGreaterThan(1.5)
  await engine(page, 'seek', t2.durationInSeconds - 4)
  await expect.poll(() => currentTitle(page), { timeout: 30_000 }).toBe(t3.title)
  await expect.poll(() => position(page), { timeout: 30_000 }).toBeGreaterThan(2)
  // The same MediaSource all along: both transitions were in one run.
  expect(await page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.src)).toBe(src)
  await engine(page, 'pause')
  await page.evaluate(() => { const c = (window as unknown as { __cap: { ended: boolean } }).__cap; c.ended = true })
  const cap = await finishCapture(page)
  const j1 = compareAround(cap, [e1.tail, e2.head], 1)
  const j2 = compareAround(cap, [e2.tail, e3.head], 1)
  console.info(`[real] ${t1.title} → ${t2.title}: ${JSON.stringify(j1)}`)
  console.info(`[real] ${t2.title} → ${t3.title}: ${JSON.stringify(j2)}`)
  // The early request and the one when the track joined the run got the same server job: no second remux.
  for (const t of [t2, t3]) {
    const own = jobs.filter((j) => j.track === t.id)
    console.info(`[real] ${t.title}: ${own.length} stream requests, jobs ${[...new Set(own.map((j) => j.job))].join(', ')}`)
    expect(own.length).toBeGreaterThanOrEqual(2)
    expect(new Set(own.map((j) => j.job)).size).toBe(1)
  }
  // About 3.5 s before each join (from the seek) and 1.5 s after it, every sample as in the files.
  for (const j of [j1, j2]) {
    expect(j.before).toBeGreaterThan(3 * 44100)
    expect(j.after).toBeGreaterThan(1.4 * 44100)
  }
})
