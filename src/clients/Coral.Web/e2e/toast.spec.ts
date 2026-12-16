import type { Locator } from '@playwright/test'
import { expect, test } from './mock-api.ts'

// Toasts are centred on the window, so their middle is above the player's play button.

const centre = async (l: Locator) => {
  const b = await l.boundingBox()
  return b ? Math.round(b.x + b.width / 2) : null
}

test('the toast is centred over the play button', async ({ page, isMobile }) => {
  test.skip(isMobile, 'the big-screen player bar')
  // The first album in the library, so the test runs on the mocked API and on the real server (CORAL_E2E=coral).
  await page.goto('/albums')
  await page.locator('.cards .card').first().click()
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  const player = page.getByRole('region', { name: 'Player' })
  const pp = player.locator('.pp')
  const toast = page.getByRole('status').filter({ hasText: 'Added to queue' })
  const sizes: [width: number, upNext: boolean][] = [[834, false], [1280, false], [1600, false], [1280, true], [1600, true]]
  for (const [width, upNext] of sizes) {
    await page.setViewportSize({ width, height: 800 })
    const button = player.getByRole('button', { name: 'Up next' })
    if ((await button.getAttribute('aria-pressed') === 'true') !== upNext) await button.click()
    await expect(button).toHaveAttribute('aria-pressed', String(upNext))
    await player.getByRole('button', { name: /^More options for / }).click()
    await page.getByRole('menuitem', { name: 'Add to queue' }).click()
    await expect(toast).toBeVisible()
    // The play button sits in the window's centre, and the toast's centre is above it.
    await expect.poll(() => centre(pp), { message: `play button at ${width}${upNext ? ', Up next open' : ''}` }).toBe(width / 2)
    await expect.poll(() => centre(toast), { message: `toast at ${width}${upNext ? ', Up next open' : ''}` }).toBe(width / 2)
  }
})
