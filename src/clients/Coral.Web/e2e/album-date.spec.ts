import { albums, expect, real, test } from './mock-api.ts'
import type { Page } from '@playwright/test'

// The album page's release date: the parts Coral knows, in the browser's language, on a phone and on a desktop.

test.beforeEach(() => test.skip(real, 'the fake library has the dates'))

async function open(page: Page, releaseDate: string, genre = 'Ambient') {
  const album = { ...albums[0], releaseDate, tracks: albums[0].tracks.map((t) => ({ ...t, genre: { ...t.genre!, name: genre } })) }
  // Routed after the mock's routes, so this answer wins
  await page.route((u) => u.pathname === `/api/albums/${album.id}`, (r) => r.fulfill({ json: album }))
  await page.goto(`/albums/${album.id}`)
  return page.locator('.hero .details')
}

for (const [locale, day, month, spoken] of [
  ['en-GB', '1 Jan 2021', 'Jan 2021', '1 January 2021'],
  ['de-DE', '1. Jan. 2021', 'Jan. 2021', '1. Januar 2021'],
]) {
  test.describe(locale, () => {
    // 11 hours behind UTC: a date read as a moment would show 31 December.
    test.use({ locale, timezoneId: 'Pacific/Pago_Pago' })

    test('shows the day, the month or the year alone', async ({ page }) => {
      const details = await open(page, '2021-01-01')
      await expect(details.getByText(day, { exact: true })).toBeVisible()
      await expect(page.locator('.hero')).toMatchAriaSnapshot(`- text: Ambient · ${spoken} · 3 tracks · 3 min`)

      await expect((await open(page, '2021-01')).getByText(month, { exact: true })).toBeVisible()
      await expect(await open(page, '2021')).toHaveText('Ambient · 2021 · 3 tracks · 3 min')
    })
  })
}

test('a long line wraps between its parts on a small phone', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 700 })
  const details = await open(page, '2021-09-14', 'Contemporary Electronic Music')
  await expect(details).toBeVisible()
  const lines = await details.evaluate((el) => ({
    height: el.getBoundingClientRect().height,
    whole: Array.from(el.querySelectorAll('.whole'), (p) => p.getBoundingClientRect().height < 20),
    fits: document.documentElement.scrollWidth <= innerWidth,
  }))
  expect(lines).toEqual({ height: 36, whole: [true, true, true], fits: true })
})
