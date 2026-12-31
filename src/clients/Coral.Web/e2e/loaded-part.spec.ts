/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { expect, gaplessTracks, real, test } from './mock-api.ts'

// The quiet fill on the seek bar: how much of the track has loaded (docs/design/web/README.md, "Player bar").

test.skip(real, 'needs the mocked stream')

/** The part of the seek bar the fill covers, in percent: where it begins and ends. */
const loaded = (page: Page) => page.getByRole('slider', { name: 'Seek' }).evaluate((bar) => {
  const fill = bar.querySelector('.loaded')?.getBoundingClientRect()
  const { left, width } = bar.getBoundingClientRect()
  return fill ? [fill.left, fill.right].map((x) => Math.round((100 * (x - left)) / width)) : null
})

test('the seek bar shows how much of the track has loaded', { tag: '@firefox' }, async ({ page, server }, info) => {
  // The server has made 8 of the track's 16 seconds.
  server.growing.set('long', 8)
  await page.goto('/')
  await page.evaluate(async (track) => {
    const engine = await import('/src/player/engine.ts') as { playTracks(t: unknown[]): void }
    engine.playTracks([track])
  }, gaplessTracks.long)
  if (info.project.name === 'phone') await page.locator('a[href="/now-playing"]').first().click()
  await page.getByRole('button', { name: 'Pause', exact: true }).filter({ visible: true }).first().click()
  await expect.poll(() => loaded(page)).toEqual([0, 50])
  server.growing.delete('long')
  await expect.poll(() => loaded(page)).toEqual([0, 100])
})
