import type { Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'
import { bigArtist } from './big-artist.ts'

// The artist page's list draws only the releases near the screen. The release with the focus stays drawn wherever
// the page scrolls, so the keys go on scrolling from it, as in Search (search-keys.spec.ts, #471). In Firefox the keys
// stop when the focused element is gone (Chromium goes on), so these tests run there too (@firefox).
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
  test(`after a track takes the focus (${how}), the keys go on scrolling`, { tag: '@firefox' }, async ({ page, isMobile, errors }) => {
    test.skip(isMobile, 'keys')
    const big = await open(page)
    const row = page.locator('.release-block .tr').nth(2)
    if (how === 'click') await row.click()
    else await row.focus()
    expect(await focusedRelease(page)).toBe(big[0].name)
    // Far past the 1,200px after which a release is no longer drawn: the focused release is still in the page, and
    // the keys still scroll. (A Page Down is a window less the bars, and less again with the player bar after a click.)
    for (let i = 0; i < 25; i++) await press(page, 'PageDown')
    const window = await content(page).evaluate((el) => el.clientHeight)
    expect(await scrollTop(page)).toBeGreaterThan(1200 + 5 * window)
    expect(await focusedRelease(page)).toBe(big[0].name)
    await press(page, 'PageUp')
    await press(page, 'End')
    await press(page, 'Home')
    expect(await scrollTop(page)).toBe(0)
    expect(errors).toEqual([])
  })
}

test('Tab never moves the page back, and goes on where it is', { tag: '@firefox' }, async ({ page, isMobile, errors }) => {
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

test('Tab from a track scrolled away skips what can\'t take the focus', { tag: '@firefox' }, async ({ page, isMobile, errors }) => {
  test.skip(isMobile, 'keys')
  const big = await open(page)
  await page.locator('.release-block .tr').first().click()
  // Scrolled so that a release's line sits just under the bars: its hidden small bar's link (tabindex -1) is the first
  // link under them, and Tab goes past it to what can take the focus.
  for (const name of [big[20].name, big[33].name]) {
    const line = page.getByRole('region', { name, exact: true })
    await expect(async () => {
      await line.scrollIntoViewIfNeeded({ timeout: 1000 })
      await expect(line.locator('.rb-line')).toBeVisible({ timeout: 1000 })
    }).toPass()
    await content(page).evaluate((el, n) => {
      const l = document.querySelector(`section[aria-label="${n}"] .rb-line`)!
      el.scrollTop += l.getBoundingClientRect().top - el.getBoundingClientRect().top - 64 - 56 - 30
    }, name)
    const at = await rest(page)
    await page.locator('.release-block .tr').first().evaluate((el) => (el as HTMLElement).focus({ preventScroll: true }))
    await page.keyboard.press('Tab')
    await expect(page.locator(':focus')).toBeInViewport()
    expect(await focusedRelease(page)).not.toBe(big[0].name)
    expect(await page.evaluate(() => (document.activeElement as HTMLElement).tabIndex)).toBe(0)
    expect(await page.evaluate(() => !!document.activeElement?.closest('[aria-hidden="true"]'))).toBe(false)
    expect(await rest(page)).toBe(at)
  }
  expect(errors).toEqual([])
})

