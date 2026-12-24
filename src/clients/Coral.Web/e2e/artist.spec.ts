import { albums, expect, real, test } from './mock-api.ts'
import type { Page } from '@playwright/test'

// The artist page: one line per release with its tracks (list), or covers (grid). Tidal Lines has the fake library's
// three albums (mock-api.ts).
test.skip(real, 'uses the fake library')

const artistId = albums[0].artists[0].id
const [low, salt, harbour] = albums

async function open(page: Page, view: 'list' | 'grid' = 'list') {
  await page.addInitScript((v) => localStorage.setItem('coral.artist.view', JSON.stringify(v)), view)
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
}

const release = (page: Page, name: string) => page.getByRole('region', { name, exact: true })
// The fake albums have no covers, so a card's name is "No cover Salt Marsh 2022".
const cover = (page: Page, a: typeof low) => page.getByRole('link', { name: new RegExp(`${a.name} ${a.releaseYear}$`) })

test('the list shows every release with its tracks, newest first', async ({ page, isMobile }) => {
  await open(page)
  await expect(page.getByText('3 albums', { exact: true })).toBeVisible()
  // Phones leave out the Discography heading: the bar with the sort and the view comes first.
  await expect(page.getByRole('heading', { level: 2, name: 'Discography' })).toHaveCount(isMobile ? 0 : 1)
  const titles = page.locator('.release-block h3')
  await expect(titles).toHaveText([harbour.name, salt.name, low.name])
  for (const a of [harbour, low]) {
    const r = release(page, a.name)
    await r.scrollIntoViewIfNeeded()
    await expect(r.getByText(`${a.releaseYear} · 3 tracks`)).toBeVisible()
    await expect(r.getByRole('listitem')).toHaveCount(3)
  }
})

test('a click on a track plays it, and the title opens the album', async ({ page }) => {
  await open(page)
  const r = release(page, salt.name)
  await r.scrollIntoViewIfNeeded()
  const row = r.locator('.tr', { hasText: `${salt.name} 2` })
  await row.click()
  await expect(row).toHaveClass(/playing/)
  await r.getByRole('heading', { name: salt.name }).getByRole('link').click()
  await expect(page).toHaveURL(new RegExp(`/albums/${salt.id}$`))
})

test('wide: the icons sit beside the title; phones: a Play circle at the right', async ({ page, isMobile }) => {
  await open(page)
  const r = release(page, harbour.name)
  const icons = [`Play ${harbour.name}`, `Shuffle ${harbour.name}`, 'Add to favourites', `More options for ${harbour.name}`]
  for (const name of icons) {
    const buttons = r.locator('.rb-line').getByRole('button', { name, exact: true })
    if (isMobile && name !== icons[0]) await expect(buttons).toBeHidden()
    else await expect(buttons.filter({ visible: true })).toHaveCount(1)
  }
  const play = r.locator('.rb-line').getByRole('button', { name: icons[0] }).filter({ visible: true })
  await expect(play).toHaveClass(isMobile ? /rb-circle/ : /^ib glass$/)
})

test('other artists are named and link to their page', async ({ page }) => {
  const guest = { id: '00000000-0000-4000-8000-0000000000a2', name: 'Shore Club', favorited: false }
  const lead = harbour.artists[0]
  const releases = albums.map((a) => ({
    id: a.id, name: a.name, type: a.type, releaseYear: a.releaseYear, createdAt: a.createdAt, favorited: a.favorited,
    artists: a.id === harbour.id ? [lead, guest] : a.artists,
  }))
  await page.route(`**/api/artists/${artistId}`, (route) => route.fulfill({ json: { ...lead, releases, featuredIn: [], remixerIn: [], inCompilation: [] } }))
  await open(page)
  const line = release(page, harbour.name).locator('.rb-details')
  await expect(line).toHaveText(/^with Shore Club · 2023 · 3 tracks/)
  await line.getByRole('link', { name: 'Shore Club' }).click()
  await expect(page).toHaveURL(new RegExp(`/artists/${guest.id}$`))
})

test('grid: a cover opens the album, and back returns to the same place', async ({ page }) => {
  // A short window, so the covers scroll.
  await page.setViewportSize({ width: page.viewportSize()!.width, height: 480 })
  await open(page, 'grid')
  await page.getByRole('button', { name: 'Sort' }).click()
  await page.getByRole('menuitemradio', { name: 'Oldest' }).click()
  const content = page.locator('.content')
  await content.evaluate((el) => { el.scrollTop = 200 })
  await expect.poll(() => content.evaluate((el) => el.scrollTop)).toBe(200)
  // The hover scrolls the cover into view, as the click would.
  await cover(page, salt).hover()
  const at = await content.evaluate((el) => el.scrollTop)
  expect(at).toBeGreaterThan(0)
  await cover(page, salt).click()
  await expect(page).toHaveURL(new RegExp(`/albums/${salt.id}$`))
  await page.goBack()
  await expect(page).toHaveURL(new RegExp(`/artists/${artistId}$`))
  await expect(page.locator('.disco-all.grid .card b')).toHaveText([low.name, salt.name, harbour.name])
  await expect.poll(() => content.evaluate((el) => el.scrollTop)).toBe(at)
})

test('the chosen view is remembered', async ({ page }) => {
  await page.goto(`/artists/${artistId}`)
  await expect(page.locator('.release-block').first()).toBeVisible()
  await page.getByRole('button', { name: 'Grid' }).click()
  await expect(page.locator('.release-block')).toHaveCount(0)
  await page.reload()
  await expect(cover(page, low)).toBeVisible()
  await expect(page.locator('.release-block')).toHaveCount(0)
})
