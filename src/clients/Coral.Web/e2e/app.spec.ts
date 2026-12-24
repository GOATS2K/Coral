import { albums, expect, real, test } from './mock-api.ts'

// Runs on a phone and a desktop size (playwright.config.ts). No fixed waits: every wait is an assertion that retries.

test('the page loads', async ({ page, errors }) => {
  await page.goto('/')
  await expect(page).toHaveTitle('Home · Coral')
  await expect(page.locator('.cards .card').first()).toBeVisible()
  expect(errors).toEqual([])
})

test('the library shows albums', async ({ page }) => {
  await page.goto('/albums')
  await expect(page).toHaveTitle('Albums · Coral')
  const cards = page.locator('.cards .card')
  await expect(cards.first()).toBeVisible()
  if (!real) for (const a of albums) await expect(cards.filter({ hasText: a.name })).toBeVisible()
})

test('playing starts', { tag: '@firefox' }, async ({ page, isMobile }) => {
  await page.goto('/albums')
  await page.locator('.cards .card').first().click()
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  // The position moves only when the audio element really plays (timeupdate), so this proves sound started.
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await expect(player.getByRole('button', { name: 'Pause' })).toBeVisible()
  if (isMobile) {
    await expect(player.locator('.progress')).toHaveAttribute('style', /width: (?!0%)[\d.]+%/, { timeout: 15_000 })
  } else {
    await expect(player.getByRole('slider', { name: 'Seek' })).toHaveAttribute('aria-valuenow', /^[1-9]/, { timeout: 15_000 })
  }
})
