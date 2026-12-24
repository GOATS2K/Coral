import type { Page } from '@playwright/test'
import { expect, real, test } from './mock-api.ts'

// Task 471: a row that has the focus stays in the page when the list scrolls away from it. In Firefox the keys stop
// scrolling when the focused row is gone (Chromium goes on), so these tests run there too (@firefox).
test.skip(real, 'needs the mocked 450 matches')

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
  if (key === 'PageDown' || key === 'End') await expect.poll(() => scrollTop(page), key).toBeGreaterThan(before)
  else await expect.poll(() => scrollTop(page), key).toBeLessThan(before)
  return rest(page)
}

for (const { type, row, focused } of [
  { type: 'Tracks', row: '.tracks .tr', focused: 'Reef Track 003' },
  { type: 'Albums', row: '.cards.wrap .card', focused: 'Reef Album 003' },
  { type: 'Artists', row: '.cards.wrap .card', focused: 'Reef Artist 003' },
]) {
  test(`${type}: the keys go on scrolling after a row takes the focus`, { tag: '@firefox' }, async ({ page, isMobile, errors }) => {
    test.skip(isMobile, 'keys')
    await page.goto(`/search?q=reef&type=${type}`)
    await expect(page.locator(row).first()).toBeVisible()
    // A click on a track focuses it; a card opens its page, so it gets the focus alone.
    if (type === 'Tracks') await page.locator(row).nth(2).click()
    else await page.locator(row).nth(2).focus()
    const has = () => page.evaluate(() => document.activeElement?.closest('.tr, .card')?.textContent ?? '')
    expect(await has()).toContain(focused)
    const last = await page.locator(row).nth(2).boundingBox()

    for (let i = 0; i < 4; i++) await press(page, 'PageDown')
    expect(await has()).toContain(focused)
    await press(page, 'End')
    await press(page, 'PageUp')
    // Only the row, its neighbours and the rows near the screen are in the page.
    expect(await page.locator(row).count()).toBeLessThan(300)
    await press(page, 'Home')
    expect(await scrollTop(page)).toBe(0)
    expect(await page.locator(row).nth(2).boundingBox()).toEqual(last)

    expect(errors).toEqual([])
  })

  test(`${type}: Tab never moves the list, and goes on where it is`, { tag: '@firefox' }, async ({ page, isMobile, errors }) => {
    test.skip(isMobile, 'keys')
    await page.goto(`/search?q=reef&type=${type}`)
    await expect(page.locator(row).first()).toBeVisible()
    const has = () => page.evaluate(() => document.activeElement?.closest('.tr, .card')?.textContent ?? '')
    for (const key of ['Tab', 'Shift+Tab']) {
      await page.locator(row).first().focus()
      await content(page).hover()
      await page.mouse.wheel(0, 6000)
      await expect.poll(() => scrollTop(page)).toBeGreaterThan(4000)
      const at = await rest(page)
      expect(await has()).toContain('001')
      await page.keyboard.press(key)
      expect(await has()).toContain('Reef')
      expect(await rest(page), key).toBe(at)
      await expect(page.locator(':focus')).toBeInViewport()
      await press(page, 'PageDown')
      await press(page, 'Home')
    }
    expect(errors).toEqual([])
  })
}
