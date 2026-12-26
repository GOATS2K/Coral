import type { Page } from '@playwright/test'
import { albums, expect, playlistId, real, test } from './mock-api.ts'

// Quick search (Ctrl+K, ⌘K on macOS): a panel over the page. The fake library (mock-api.ts) has the artist Tidal
// Lines, the albums Low Tide, Salt Marsh and Harbour Lights (tracks "Low Tide 1"…), and the playlist Night Drive.
test.skip(real, 'needs the fake library')

const keys = 'ControlOrMeta+k'
const salt = albums[1]

const panel = (page: Page) => page.getByRole('dialog', { name: 'Quick search' })
const field = (page: Page) => panel(page).getByRole('combobox')
const option = (page: Page, name: RegExp | string) => panel(page).getByRole('option', { name })

async function open(page: Page) {
  // The keys work once the signed-in shell shows.
  await expect(page.getByRole('navigation', { name: 'Library' })).toBeVisible()
  await page.keyboard.press(keys)
  await expect(panel(page)).toBeVisible()
  await expect(field(page)).toBeFocused()
}

test('the keys do nothing at phone width', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'phone only')
  await page.goto('/albums')
  await expect(page.locator('.cards .card').first()).toBeVisible()
  await page.keyboard.press(keys)
  await page.keyboard.press(keys)
  await expect(page.locator('dialog.qs')).toHaveCount(0)
})

test.describe('desktop', () => {
  test.skip(({ isMobile }) => isMobile, 'phones have no keyboard: nothing changes there')

  test('the keys open and close it, and Esc closes it; the page and its scroll stay', { tag: '@firefox' }, async ({ page, errors }) => {
    await page.goto('/albums')
    await expect(page.locator('.cards .card').first()).toBeVisible()
    const scrollTop = () => page.locator('.content').evaluate((el) => el.scrollTop)
    await page.locator('.content').evaluate((el) => { el.scrollTop = 120 })
    const before = await scrollTop()
    await open(page)
    await page.keyboard.press(keys)
    await expect(panel(page)).toHaveCount(0)
    await open(page)
    await field(page).pressSequentially('low')
    await expect(option(page, /Low Tide 1/)).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(panel(page)).toHaveCount(0)
    await expect(page).toHaveURL(/\/albums$/)
    expect(await scrollTop()).toBe(before)
    // The text starts empty each time.
    await open(page)
    await expect(field(page)).toHaveValue('')
    expect(errors).toEqual([])
  })

  test('opens from the sidebar field; its text and the URL stay, and focus goes back to it', { tag: '@firefox' }, async ({ page }) => {
    await page.goto('/')
    const sidebar = page.getByRole('searchbox', { name: 'Search' })
    await sidebar.focus()
    await open(page)
    // Space types a space.
    await field(page).pressSequentially('low tide')
    await expect(field(page)).toHaveValue('low tide')
    await expect(option(page, /Low Tide 2/)).toBeVisible()
    await page.keyboard.press(keys)
    await expect(panel(page)).toHaveCount(0)
    await expect(sidebar).toBeFocused()
    await expect(sidebar).toHaveValue('')
    await expect(page).toHaveURL(/\/$/)
  })

  test('focus goes back to a card', { tag: '@firefox' }, async ({ page }) => {
    await page.goto('/albums')
    const card = page.locator('.cards .card').first()
    await card.focus()
    await open(page)
    await page.keyboard.press('Escape')
    await expect(card).toBeFocused()
  })

  test('a track plays alone and the page stays', async ({ page }) => {
    await page.goto('/albums')
    await open(page)
    await field(page).pressSequentially('low tide')
    await expect(option(page, /Low Tide 1/)).toBeVisible()
    // The top result is the album Low Tide; Down moves to the first track.
    await expect(option(page, /^Low Tide Album/)).toHaveAttribute('aria-selected', 'true')
    await page.keyboard.press('ArrowDown')
    await page.keyboard.press('ArrowDown')
    await expect(option(page, /Low Tide 2/)).toHaveAttribute('aria-selected', 'true')
    await page.keyboard.press('Enter')
    await expect(panel(page)).toHaveCount(0)
    await expect(page.locator('.player').getByText('Low Tide 2')).toBeVisible()
    await expect(page).toHaveURL(/\/albums$/)
  })

  for (const [what, text, url] of [
    ['an album', 'salt', `/albums/${salt.id}`],
    ['an artist', 'tidal', `/artists/${salt.artists[0].id}`],
    ['a playlist', 'night', `/playlists/${playlistId}`],
    ['Show all results', 'harbour', '/search?q=harbour'],
  ] as const) {
    test(`Enter opens ${what}`, async ({ page }) => {
      await page.goto('/')
      await open(page)
      await field(page).pressSequentially(text)
      const first = panel(page).getByRole('option').first()
      await expect(first).toHaveAttribute('aria-selected', 'true')
      if (what === 'Show all results') {
        // Down stops at the last row.
        for (let i = 0; i < 8; i++) await page.keyboard.press('ArrowDown')
        await expect(option(page, /Show all results/)).toHaveAttribute('aria-selected', 'true')
      }
      await page.keyboard.press('Enter')
      await expect(panel(page)).toHaveCount(0)
      await expect(page).toHaveURL(new RegExp(`${url.replace('?', '\\?')}$`))
    })
  }

  test('a late answer for older text never replaces the newer rows', async ({ page, server }) => {
    const low = server.hold(/^\/api\/search$/, 'low')
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('low')
    await expect.poll(low.requests).toBe(1)
    await field(page).fill('salt')
    await expect(option(page, /^Salt Marsh Album/)).toBeVisible()
    const late = page.waitForResponse((r) => r.url().includes('query=low'))
    low.release()
    await late
    await expect(option(page, /^Salt Marsh Album/)).toBeVisible()
    await expect(option(page, /Low Tide/)).toHaveCount(0)
  })

  test('Enter before the answer picks the first row of the new text', async ({ page, server }) => {
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('low')
    await expect(option(page, /^Low Tide Album/)).toBeVisible()
    const salty = server.hold(/^\/api\/search$/, 'salt')
    await field(page).fill('salt')
    await page.keyboard.press('Enter')
    // The rows of "low" still show: Enter waits for the answer for "salt".
    await expect(option(page, /^Low Tide Album/)).toBeVisible()
    await expect.poll(salty.requests).toBe(1)
    await expect(page).toHaveURL(/\/$/)
    salty.release()
    await expect(panel(page)).toHaveCount(0)
    await expect(page).toHaveURL(new RegExp(`/albums/${salt.id}$`))
  })

  test('typing again cancels a waiting Enter', async ({ page, server }) => {
    await page.goto('/')
    await open(page)
    const salty = server.hold(/^\/api\/search$/, 'salt')
    await field(page).pressSequentially('salt')
    await page.keyboard.press('Enter')
    await field(page).press('Backspace')
    await expect(option(page, /^Salt Marsh Album/)).toBeVisible()
    salty.release()
    await expect(panel(page)).toBeVisible()
    await expect(page).toHaveURL(/\/$/)
  })

  test('no results', async ({ page }) => {
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('zzz')
    await expect(panel(page).getByRole('status')).toHaveText(/No results for “zzz”/)
    await expect(panel(page).getByRole('listbox')).toHaveCount(0)
    await expect(option(page, /Show all results/)).toHaveCount(0)
    await page.keyboard.press('Enter')
    await expect(panel(page)).toBeVisible()
  })

  test('an error shows Try again, and Tab stays inside', { tag: '@firefox' }, async ({ page, server }) => {
    server.fail(/^\/api\/search$/)
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('salt')
    await expect(panel(page).getByRole('alert')).toBeVisible()
    const retry = panel(page).getByRole('button', { name: 'Try again' })
    await page.keyboard.press('Tab')
    await expect(retry).toBeFocused()
    await page.keyboard.press('Tab')
    await expect(field(page)).toBeFocused()
    await retry.click()
    await expect(option(page, /^Salt Marsh Album/)).toBeVisible()
  })

  test('tracks show key and BPM when they are on in Settings', async ({ page }) => {
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('low tide')
    const one = option(page, /Low Tide 1/)
    await expect(one).toBeVisible()
    await expect(panel(page).locator('.k, .bpm')).toHaveCount(0)
    await page.evaluate(() => { localStorage.setItem('coral.showKey', 'true'); localStorage.setItem('coral.showBpm', 'true') })
    await page.reload()
    await open(page)
    await field(page).pressSequentially('low tide')
    await expect(one.locator('.k')).toHaveText('8A')
    await expect(one.locator('.bpm')).toHaveText('174 BPM')
    await expect(one).toHaveAttribute('aria-description', 'Key 8A. 174 BPM')
    // The selection's "Play" doesn't move them.
    const before = await one.locator('.k').boundingBox()
    await one.hover()
    await expect(one).toHaveAttribute('aria-selected', 'true')
    expect(await one.locator('.k').boundingBox()).toEqual(before)
  })

  test('the mouse selects and picks', async ({ page }) => {
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('salt')
    const row = option(page, /Salt Marsh 2/)
    await row.hover()
    await expect(row).toHaveAttribute('aria-selected', 'true')
    await row.click()
    await expect(panel(page)).toHaveCount(0)
    await expect(page.locator('.player').getByText('Salt Marsh 2')).toBeVisible()
  })

  test('an album without an artist shows no lone dot', async ({ page }) => {
    // Two albums without artists, as while a scan runs: the first is the top result, the other a row.
    const bare = albums.slice(1, 3).map((a) => ({ ...a, artists: [], releaseYear: 2013 }))
    await page.route((u) => u.pathname === '/api/search', (r) => r.fulfill({ json: {
      availableRecords: 0, totalRecords: 2, resultCount: 2,
      data: { topResult: { kind: 'Album', album: bare[0] }, artists: [], albums: bare, tracks: [], totalArtists: 0, totalAlbums: 2, totalTracks: 0 },
    } }))
    await page.goto('/')
    await open(page)
    await field(page).pressSequentially('bare')
    await expect(option(page, /Salt Marsh/)).toHaveText(/Salt Marsh\s*Album(Open)?$/)
    await expect(option(page, /Harbour Lights/)).toHaveText(/Harbour Lights\s*2013(Open)?$/)
  })

  test('it does not open over a dialog', async ({ page }) => {
    await page.goto('/playlists')
    await page.getByRole('button', { name: 'New playlist' }).first().click()
    const name = page.getByRole('dialog').getByRole('textbox')
    await expect(name).toBeFocused()
    await page.keyboard.press(keys)
    await expect(panel(page)).toHaveCount(0)
    await expect(name).toBeFocused()
  })
})
