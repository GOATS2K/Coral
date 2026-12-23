import type { Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// Settings › Now playing › Time: the time left or the total time at the right end of the seek bar.

test.beforeEach(() => test.skip(real, 'needs the fake library'))

const time = (page: Page) => page.locator('.end-time').filter({ visible: true })

test('the time switches with a click and in Settings, and is kept', async ({ page }, info) => {
  await page.goto(`/albums/${albums[0].id}`)
  await page.getByRole('button', { name: 'Play', exact: true }).first().click()
  // On a phone the times are on the Now playing page, which the mini player opens.
  if (info.project.name === 'phone') await page.locator('a[href="/now-playing"]').first().click()
  await expect(time(page)).toHaveText(/^-\d+:\d\d$/)
  await time(page).click()
  await expect(time(page)).toHaveText(/^\d+:\d\d$/)

  await time(page).click()
  await time(page).click()

  await page.goto('/settings')
  const row = page.getByRole('button', { name: /^Time/ })
  await expect(row).toContainText('Total')
  const remaining = page.getByRole('menuitemradio', { name: /^Remaining/ })
  await expect(async () => {
    if (!await remaining.isVisible()) await row.click()
    await remaining.click({ timeout: 1000 })
    await expect(row).toContainText('Remaining', { timeout: 1000 })
  }).toPass()
  await page.reload()
  await expect(page.getByRole('button', { name: /^Time/ })).toContainText('Remaining')
})
