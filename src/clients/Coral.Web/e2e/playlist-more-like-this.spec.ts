import type { Page, Route } from '@playwright/test'
import { expect, playlistId, real, suggestions, test } from './mock-api.ts'

// The playlist page's More like this: rows, + (✓ and the row above), refresh, Show more, the empty line, an empty
// playlist, a slow answer and Don't recommend.
test.skip(real, 'needs the mocked playlist')

const recsPath = (u: URL) => u.pathname === `/api/playlists/${playlistId}/recommendations`

/** Answers the playlist's recommendations with `list` and counts the requests (dev's StrictMode may ask twice on load). */
async function recommend(page: Page, list = suggestions) {
  const asked = { n: 0 }
  await page.route(recsPath, (r) => { asked.n++; return r.fulfill({ json: list }) })
  return asked
}

const section = (page: Page) => page.locator('section.recs')
const playlistRows = (page: Page) => page.locator('.tracks').first().locator('.tr')
const recRows = (page: Page) => section(page).locator('.tr')

test('rows show with the heading and refresh', async ({ page, errors }) => {
  await recommend(page)
  await page.goto(`/playlists/${playlistId}`)
  await expect(section(page).getByRole('heading', { name: 'More like this' })).toBeVisible()
  await expect(section(page).getByRole('button', { name: 'New recommendations' })).toBeVisible()
  await expect(recRows(page)).toHaveCount(10)
  await expect(recRows(page).first()).toHaveAccessibleName('Suggestion 1')
  await expect(section(page).getByRole('button', { name: 'Add Suggestion 1 to this playlist' })).toBeVisible()
  expect(errors).toEqual([])
})

test('+ adds the track above, turns to ✓ and keeps its place; Undo turns it back', async ({ page, errors }) => {
  const asked = await recommend(page)
  await page.goto(`/playlists/${playlistId}`)
  await expect(playlistRows(page)).toHaveCount(1)
  await expect(recRows(page)).toHaveCount(10)
  const loads = asked.n
  const plus = section(page).getByRole('button', { name: 'Add Suggestion 3 to this playlist' })
  await plus.scrollIntoViewIfNeeded()
  const before = (await plus.boundingBox())!.y
  await plus.click()

  const done = section(page).getByRole('button', { name: 'Suggestion 3 added' })
  await expect(done).toBeVisible()
  const toast = page.getByRole('status').filter({ hasText: 'Added to Night Drive' })
  await expect(toast).toBeVisible()
  await expect(playlistRows(page)).toHaveCount(2)
  await expect(playlistRows(page).nth(1)).toHaveAccessibleName('Suggestion 3')
  await expect(page.locator('.hero .details')).toHaveText(/2 tracks/)
  await expect.poll(async () => Math.abs((await done.boundingBox())!.y - before)).toBeLessThanOrEqual(1)
  // The add reloads the playlist only: the suggestions stay, with their ✓.
  expect(asked.n).toBe(loads)

  await toast.getByRole('button', { name: 'Undo' }).click()
  await expect(playlistRows(page)).toHaveCount(1)
  await expect(section(page).getByRole('button', { name: 'Add Suggestion 3 to this playlist' })).toBeVisible()
  expect(asked.n).toBe(loads)
  expect(errors).toEqual([])
})

test('refresh asks again, and ✓ rows go back to +', async ({ page }) => {
  const asked = await recommend(page)
  await page.goto(`/playlists/${playlistId}`)
  await section(page).getByRole('button', { name: 'Add Suggestion 1 to this playlist' }).click()
  await expect(section(page).getByRole('button', { name: 'Suggestion 1 added' })).toBeVisible()
  await expect(playlistRows(page)).toHaveCount(2)
  const loads = asked.n
  await section(page).getByRole('button', { name: 'Show more' }).click()
  await expect(recRows(page)).toHaveCount(suggestions.length)

  await section(page).getByRole('button', { name: 'New recommendations' }).click()
  await expect.poll(() => asked.n).toBe(loads + 1)
  await expect(section(page).getByRole('button', { name: 'Add Suggestion 1 to this playlist' })).toBeVisible()
  await expect(recRows(page)).toHaveCount(10)
})

test('Show more adds 50 rows until all are there', async ({ page }) => {
  await recommend(page, Array.from({ length: 125 }, (_, i) => ({ ...suggestions[0], id: `more-${i}`, title: `More ${i}` })))
  await page.goto(`/playlists/${playlistId}`)
  const more = section(page).getByRole('button', { name: 'Show more' })
  for (const n of [10, 60, 110]) {
    await expect(recRows(page)).toHaveCount(n)
    await more.click()
  }
  await expect(recRows(page)).toHaveCount(125)
  await expect(more).toHaveCount(0)
})

test('no suggestions shows the empty line', async ({ page }) => {
  await recommend(page, [])
  await page.goto(`/playlists/${playlistId}`)
  await expect(section(page).getByText('Coral hasn’t analysed these tracks yet.')).toBeVisible()
  await expect(recRows(page)).toHaveCount(0)
  await expect(section(page).getByRole('button', { name: 'Show more' })).toHaveCount(0)
})

test('an empty playlist has no More like this', async ({ page }) => {
  const asked = await recommend(page)
  await page.route((u) => u.pathname === `/api/playlists/${playlistId}`, (r) => r.fulfill({
    json: {
      id: playlistId, name: 'Night Drive', description: '', trackCount: 0, durationInSeconds: 0, artworks: [], tracks: [], gone: [],
      createdAt: '2026-12-10T12:00:00Z', updatedAt: '2026-12-10T12:00:00Z',
    },
  }))
  await page.goto(`/playlists/${playlistId}`)
  await expect(page.getByText('Playlist · 0 tracks')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'More like this' })).toHaveCount(0)
  expect(asked.n).toBe(0)
})

test('a slow answer does not hold back the playlist', async ({ page }) => {
  let release = () => {}
  const held = new Promise<void>((done) => { release = done })
  await page.route(recsPath, async (r: Route) => { await held; await r.fulfill({ json: suggestions }) })
  await page.goto(`/playlists/${playlistId}`)
  await expect(playlistRows(page)).toHaveCount(1)
  await expect(page.getByRole('heading', { name: 'More like this' })).toHaveCount(0)
  release()
  await expect(recRows(page)).toHaveCount(10)
})

test('a failed answer hides the section', async ({ page }) => {
  await page.route(recsPath, (r) => r.fulfill({ status: 500, json: { error: 'Broken' } }))
  await page.goto(`/playlists/${playlistId}`)
  await expect(playlistRows(page)).toHaveCount(1)
  await expect(page.locator('.hero .details')).toHaveText(/1 track/)
  await expect(page.getByRole('heading', { name: 'More like this' })).toHaveCount(0)
})

test('a click on a suggestion plays it', async ({ page }) => {
  await recommend(page)
  await page.goto(`/playlists/${playlistId}`)
  await recRows(page).nth(1).locator('.t').click()
  await expect(recRows(page).nth(1)).toHaveClass(/playing/)
})

test('the player bar’s menu hides the playing track, which plays on', async ({ page, isMobile }) => {
  test.skip(isMobile, 'the phone’s mini player has no menu')
  await recommend(page)
  await page.route((u) => u.pathname.startsWith('/api/recommendations/excluded-tracks/'), (r) => r.fulfill({ status: 204 }))
  await page.goto(`/playlists/${playlistId}`)
  await recRows(page).first().locator('.t').click()
  const more = page.getByRole('region', { name: 'Player' }).getByRole('button', { name: 'More options for Suggestion 1' })
  await more.click()
  await page.getByRole('menuitem', { name: 'Don’t recommend this track' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Hidden from recommendations' })).toBeVisible()
  await expect(recRows(page).first()).toHaveAccessibleName('Suggestion 2')
  await more.click()
  await expect(page.getByRole('menuitem', { name: 'Recommend this track again' })).toBeVisible()
})

test('Don’t recommend takes the row out at once', async ({ page, isMobile }) => {
  await recommend(page)
  await page.route((u) => u.pathname.startsWith('/api/recommendations/excluded-tracks/'), (r) => r.fulfill({ status: 204 }))
  await page.goto(`/playlists/${playlistId}`)
  const row = recRows(page).first()
  await expect(row).toHaveAccessibleName('Suggestion 1')
  if (isMobile) await row.getByRole('button', { name: 'More options for Suggestion 1' }).click()
  else await row.click({ button: 'right' })
  await page.getByRole('menuitem', { name: 'Don’t recommend this track' }).click()
  await expect(recRows(page).first()).toHaveAccessibleName('Suggestion 2')
  await expect(recRows(page)).toHaveCount(10)
})
