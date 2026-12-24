import type { Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'
import { bigArtist } from './big-artist.ts'

// The artist page's list draws only the releases near the screen. The release with the focus stays drawn wherever
// the page scrolls, so the keys go on scrolling from it, as in Search (search-keys.spec.ts, #471). In Firefox the keys
// stop when the focused element is gone (Chromium goes on), so playwright.config.ts runs this file there too.
test.skip(real, 'needs the mocked 300 releases')

const artistId = albums[0].artists[0].id
const content = (page: Page) => page.locator('.content')
const scrollTop = (page: Page) => content(page).evaluate((el) => el.scrollTop)
/** The scroll position once it has stood still for 100 ms. */
async function rest(page: Page) {
  return content(page).evaluate((el) => new Promise<number>((done) => {
    let at = el.scrollTop, since = performance.now()
    const look = () => {
      if (el.scrollTop !== at) { at = el.scrollTop; since = performance.now() }
      if (performance.now() - since > 100) done(at); else requestAnimationFrame(look)
    }
    look()
  }))
}
async function press(page: Page, key: string) {
  const before = await rest(page)
  await page.keyboard.press(key)
  if (key === 'PageDown' || key === 'End' || key === 'ArrowDown') await expect.poll(() => scrollTop(page), key).toBeGreaterThan(before)
  else await expect.poll(() => scrollTop(page), key).toBeLessThan(before)
  return rest(page)
}

async function open(page: Page) {
  await page.addInitScript(() => localStorage.setItem('coral.artist.view', JSON.stringify('list')))
  const { big } = await bigArtist(page)
  await page.goto(`/artists/${artistId}`)
  await expect(page.locator('.release-block .tr').first()).toBeVisible()
  return big
}
const focusedRelease = (page: Page) => page.evaluate(() => document.activeElement?.closest('.release-block')?.getAttribute('aria-label') ?? '')

for (const how of ['click', 'keys'] as const) {
  test(`after a track takes the focus (${how}), the keys go on scrolling`, async ({ page, isMobile, errors }) => {
    test.skip(isMobile, 'keys')
    const big = await open(page)
    const row = page.locator('.release-block .tr').nth(2)
    if (how === 'click') await row.click()
    else await row.focus()
    expect(await focusedRelease(page)).toBe(big[0].name)
    // Far past 1,200px: the focused release is still in the page, and the keys still scroll.
    for (let i = 0; i < 25; i++) await press(page, 'PageDown')
    expect(await scrollTop(page)).toBeGreaterThan(15000)
    expect(await focusedRelease(page)).toBe(big[0].name)
    await press(page, 'PageUp')
    await press(page, 'End')
    await press(page, 'Home')
    expect(await scrollTop(page)).toBe(0)
    expect(errors).toEqual([])
  })
}

test('Tab never moves the page back, and goes on where it is', async ({ page, isMobile, errors }) => {
  test.skip(isMobile, 'keys')
  const big = await open(page)
  await page.locator('.release-block .tr').first().focus()
  await content(page).hover()
  await page.mouse.wheel(0, 12000)
  await expect.poll(() => scrollTop(page)).toBeGreaterThan(8000)
  const at = await rest(page)
  expect(await focusedRelease(page)).toBe(big[0].name)
  await page.keyboard.press('Tab')
  expect(await focusedRelease(page)).not.toBe(big[0].name)
  expect(await rest(page)).toBe(at)
  await expect(page.locator(':focus')).toBeInViewport()
  await press(page, 'PageDown')
  expect(errors).toEqual([])
})
