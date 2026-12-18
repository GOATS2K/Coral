import type { Page } from '@playwright/test'
import { albums, expect, real, test, type MockServer } from './mock-api.ts'

// Like / Dislike (task 318): the player's buttons while a More like this track plays, and the More like this row
// menu, at both sizes. Rate, change and clear, and what the server gets.
test.skip(real, 'needs the mocked ratings')

const lowTide = albums[0]
const saltMarsh = albums[1].tracks
const seed = lowTide.tracks[0].id

/** Plays Low Tide (paused at once), with Salt Marsh as every track's More like this, and opens More like this. */
async function start(page: Page, isMobile: boolean) {
  await page.route((u) => /^\/api\/tracks\/[^/]+\/recommendations$/.test(u.pathname), (r) => r.fulfill({ json: saltMarsh }))
  await page.goto(`/albums/${lowTide.id}`)
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await player.getByRole('button', { name: 'Pause' }).click()
  if (isMobile) {
    await player.getByRole('link', { name: /Low Tide 1/ }).click()
    await expect(page.locator('.npp')).toBeVisible()
  } else {
    await player.getByRole('button', { name: 'Up next' }).click()
  }
  const list = page.locator(isMobile ? '.npp' : '.np')
  await expect(list.getByRole('listitem', { name: 'Salt Marsh 2' })).toBeVisible()
  return list
}

/** The Like / Dislike buttons: in the player bar on wide screens, on the Now playing page on narrow ones. */
const rateGroup = (page: Page, isMobile: boolean) =>
  (isMobile ? page.locator('.npp-title') : page.getByRole('region', { name: 'Player' })).getByRole('group', { name: 'Rate this track' })

function rows(server: MockServer) {
  return server.ratings.map(({ trackId, rating, source, seedTrackId }) => ({ trackId, rating, source, seedTrackId }))
}

test('an album track has no Like or Dislike', async ({ page, isMobile }) => {
  await start(page, isMobile)
  await expect(isMobile ? page.locator('.npp-title h1') : page.getByRole('region', { name: 'Player' })).toContainText('Low Tide 1')
  await expect(page.getByRole('group', { name: 'Rate this track' })).toHaveCount(0)
})

test('a More like this track can be liked, disliked and cleared', async ({ page, isMobile, server, errors }) => {
  const list = await start(page, isMobile)
  await list.getByRole('listitem', { name: 'Salt Marsh 2' }).getByRole('button', { name: 'Play Salt Marsh 2' }).click()
  const pause = page.getByRole('button', { name: 'Pause' }).filter({ visible: true }).first()
  await pause.click()

  const group = rateGroup(page, isMobile)
  const like = group.getByRole('button', { name: 'Like', exact: true })
  const dislike = group.getByRole('button', { name: 'Dislike', exact: true })
  await expect(like).toHaveAttribute('aria-pressed', 'false')

  await like.click()
  await expect(like).toHaveAttribute('aria-pressed', 'true')
  await expect.poll(() => rows(server)).toEqual([{ trackId: saltMarsh[1].id, rating: 'Up', source: 'MoreLikeThis', seedTrackId: seed }])

  await dislike.click()
  await expect(dislike).toHaveAttribute('aria-pressed', 'true')
  await expect(like).toHaveAttribute('aria-pressed', 'false')
  await expect.poll(() => rows(server)).toEqual([{ trackId: saltMarsh[1].id, rating: 'Down', source: 'MoreLikeThis', seedTrackId: seed }])

  await dislike.click()
  await expect(dislike).toHaveAttribute('aria-pressed', 'false')
  await expect.poll(() => server.ratings.length).toBe(0)
  expect(errors).toEqual([])
})

test('a failed save puts the old rating back and says so', async ({ page, isMobile, server }) => {
  const list = await start(page, isMobile)
  await list.getByRole('listitem', { name: 'Salt Marsh 2' }).getByRole('button', { name: 'Play Salt Marsh 2' }).click()
  await page.getByRole('button', { name: 'Pause' }).filter({ visible: true }).first().click()
  await page.route((u) => u.pathname.startsWith('/api/recommendations/ratings/'), (r) => r.fulfill({ status: 500, json: { error: 'Something went wrong.' } }))

  const like = rateGroup(page, isMobile).getByRole('button', { name: 'Like', exact: true })
  await like.click()
  await expect(page.getByRole('status').filter({ hasText: 'Can’t save your rating. Try again.' })).toBeVisible()
  await expect(like).toHaveAttribute('aria-pressed', 'false')
  expect(server.ratings).toEqual([])
})

test('a More like this row is rated from its menu', async ({ page, isMobile, server, errors }) => {
  const list = await start(page, isMobile)
  const row = list.getByRole('listitem', { name: 'Salt Marsh 3' })
  const item = (name: string) => page.getByRole('menuitemradio', { name, exact: true })
  const open = async (name: string) => {
    await expect(async () => {
      if (!await item(name).isVisible()) {
        if (isMobile) await row.getByRole('button', { name: 'More options for Salt Marsh 3' }).click()
        else await row.click({ button: 'right' })
      }
      await expect(item(name)).toBeVisible({ timeout: 1000 })
    }).toPass()
    return item(name)
  }
  /**
   * Opens the menu and picks an item. A scroll closes the menu (MenuHost), on a slow machine even after it opened, so
   * the item can go away before the click lands: open and click again until a click lands. A landed click closes the
   * menu, so a pick is never made twice.
   */
  const pick = async (name: string) => {
    await expect(async () => {
      await open(name)
      await item(name).click({ timeout: 1000 })
    }).toPass()
  }

  await pick('Like')
  await expect.poll(() => rows(server)).toEqual([{ trackId: saltMarsh[2].id, rating: 'Up', source: 'MoreLikeThis', seedTrackId: seed }])
  if (isMobile) {
    await expect(row.getByRole('img', { name: 'Liked' })).toBeVisible()
    await expect(page.getByRole('status').filter({ hasText: 'Coral will recommend' })).toHaveCount(0)
  } else {
    await expect(page.getByRole('status').filter({ hasText: 'Coral will recommend more tracks like Salt Marsh 3' })).toBeVisible()
  }

  await pick('Dislike')
  await expect.poll(() => rows(server)).toEqual([{ trackId: saltMarsh[2].id, rating: 'Down', source: 'MoreLikeThis', seedTrackId: seed }])
  if (isMobile) await expect(row.getByRole('img', { name: 'Disliked' })).toBeVisible()
  else await expect(page.getByRole('status').filter({ hasText: 'Coral will recommend fewer tracks like Salt Marsh 3' })).toBeVisible()

  await expect(await open('Dislike')).toHaveAttribute('aria-checked', 'true')
  await pick('Dislike')
  await expect.poll(() => server.ratings.length).toBe(0)
  if (isMobile) await expect(row.getByRole('img', { name: /Liked|Disliked/ })).toHaveCount(0)
  else await expect(page.getByRole('status').filter({ hasText: 'Rating removed' })).toBeVisible()
  expect(errors).toEqual([])
})

test('ratings saved before show on load', async ({ page, isMobile, server }) => {
  server.ratings = [{ trackId: saltMarsh[1].id, rating: 'Up', source: 'MoreLikeThis', seedTrackId: seed, playlistId: null }]
  const list = await start(page, isMobile)
  const row = list.getByRole('listitem', { name: 'Salt Marsh 2' })
  if (isMobile) await expect(row.getByRole('img', { name: 'Liked' })).toBeVisible()
  await row.getByRole('button', { name: 'Play Salt Marsh 2' }).click()
  await page.getByRole('button', { name: 'Pause' }).filter({ visible: true }).first().click()
  await expect(rateGroup(page, isMobile).getByRole('button', { name: 'Like', exact: true })).toHaveAttribute('aria-pressed', 'true')
})

test('an autoplay track is rated with its seed', async ({ page, isMobile, server }) => {
  await page.route((u) => /^\/api\/tracks\/[^/]+\/recommendations$/.test(u.pathname), (r) => r.fulfill({ json: saltMarsh }))
  await page.goto(`/albums/${lowTide.id}`)
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  // Skip to Low Tide 3; when it ends, ∞ plays More like this for it.
  for (const n of [2, 3]) {
    await player.getByRole('button', { name: 'Next track' }).click()
    await expect(player).toContainText(`Low Tide ${n}`)
  }
  await expect(player).toContainText('Salt Marsh 1', { timeout: 15_000 })
  await player.getByRole('button', { name: 'Pause' }).click()
  if (isMobile) await player.getByRole('link', { name: /Salt Marsh 1/ }).click()

  await rateGroup(page, isMobile).getByRole('button', { name: 'Like', exact: true }).click()
  await expect.poll(() => rows(server)).toEqual([{ trackId: saltMarsh[0].id, rating: 'Up', source: 'Autoplay', seedTrackId: lowTide.tracks[2].id }])
})
