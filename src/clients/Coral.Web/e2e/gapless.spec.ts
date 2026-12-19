import type { Page } from '@playwright/test'
import { compare, finishCapture, reference, startCapture, type Comparison } from './capture.ts'
import { expect, gaplessTracks, real, test, type GaplessName } from './mock-api.ts'

// Gapless playback of lossless tracks (docs/plans/368-coral-web-gapless-playback-for-lossless.md): the fixtures are
// one recording cut in 3 FLAC tracks (e2e/fixtures/make-gapless.sh). The player's output is recorded sample by
// sample and compared with the tracks joined: no missing, extra or silent samples at a join.

test.skip(real, 'plays the mocked fixtures')

type Engine = typeof import('../src/player/engine.ts')
type Track = (typeof gaplessTracks)[GaplessName]

/** Calls the engine the app uses (the same module, so the same store and audio element). */
async function engine(page: Page, f: string, ...args: unknown[]) {
  await page.evaluate(async ([name, a]) => {
    const m = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    m[name as string](...(a as unknown[]))
  }, [f, args] as const)
}

async function openPlayer(page: Page) {
  await page.goto('/')
  await startCapture(page)
  await engine(page, 'setVolume', 1)
}

const play = (page: Page, names: GaplessName[]) => engine(page, 'playTracks', names.map((n) => gaplessTracks[n] as Track), 0)

const state = (page: Page) => page.evaluate(() => (window as unknown as { __coral: { gapless: () => unknown } }).__coral.gapless()) as Promise<{
  entries: { title: string; key: string; offset: number; end: number | null; appended: number[]; segments: number; ended: boolean }[]
  buffered: [number, number][]
  ended: boolean
} | null>

function report(name: string, c: Comparison) {
  console.info(`[gapless] ${name}: compared ${c.compared}/${c.expected} samples from ${c.from}, max diff ${c.maxDiff}, first bad ${c.firstBad}; joins ${c.joins.map((j) => `@${j.at} shift ${j.shift} silence ${j.silence} diff ${j.maxDiff}`).join(', ')}`)
}

function expectExact(c: Comparison) {
  expect(c.firstBad).toBe(-1)
  expect(c.maxDiff).toBeLessThanOrEqual(1)
  expect(c.compared).toBe(c.expected)
  for (const j of c.joins) expect(j).toMatchObject({ shift: 0 })
}

test('three FLAC tracks play without a gap', async ({ page }) => {
  await openPlayer(page)
  const refs = await Promise.all((['t1', 't2', 't3'] as const).map((n) => reference(page, n)))
  await play(page, ['t1', 't2', 't3'])
  const c = compare(await finishCapture(page), refs)
  report('t1+t2+t3', c)
  expectExact(c)
  expect(c.joins).toHaveLength(2)
})
