/// <reference lib="dom" />
import type { Locator, Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// The volume follows the slider while it is dragged. The seek slider still seeks once, when the drag ends.

test.beforeEach(({ isMobile }) => {
  test.skip(real, 'needs the fake library')
  test.skip(isMobile, 'the phone’s player bar has no volume')
})

const audio = (page: Page) => page.evaluate(() => {
  const a = (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio
  return { volume: a.volume, time: a.currentTime, paused: a.paused }
})

/** Presses at `from` (0...1 along the slider), moves to each of `to`, and calls `each` after every step. */
async function drag(page: Page, slider: Locator, from: number, to: number[], each: (share: number) => Promise<void>) {
  const box = (await slider.boundingBox())!
  const at = (share: number) => [box.x + box.width * share, box.y + box.height / 2] as const
  await page.mouse.move(...at(from))
  await page.mouse.down()
  await each(from)
  for (const share of to) {
    await page.mouse.move(...at(share))
    await each(share)
  }
  await page.mouse.up()
}

test('the volume follows a drag, and the seek slider seeks when let go', { tag: '@firefox' }, async ({ page }) => {
  await page.goto(`/albums/${albums[0].id}`)
  await page.getByRole('button', { name: 'Play', exact: true }).first().click()
  const bar = page.locator('.player')
  await expect(bar.getByRole('button', { name: 'Pause' })).toBeVisible()
  await bar.getByRole('button', { name: 'Pause' }).click()
  await expect.poll(async () => (await audio(page)).paused).toBe(true)

  const volume = page.getByRole('slider', { name: 'Volume', exact: true })
  await drag(page, volume, 0.9, [0.7, 0.5, 0.3], async (share) => {
    await expect.poll(async () => (await audio(page)).volume).toBeCloseTo(share, 1)
  })
  // Firefox gives whole pixels, and one pixel of the slider is 1%.
  await expect(volume).toHaveAttribute('aria-valuetext', /^(29|30|31)%$/)

  const seek = page.getByRole('slider', { name: 'Seek' }).filter({ visible: true })
  const before = (await audio(page)).time
  await drag(page, seek, 0.2, [0.4, 0.6], async () => {
    expect((await audio(page)).time).toBe(before)
  })
  await expect.poll(async () => (await audio(page)).time).toBeGreaterThan(before + 1)
})
