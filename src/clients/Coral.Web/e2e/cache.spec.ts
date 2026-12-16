import type { Page } from '@playwright/test'
import { albums, expect, playlistId, real, test } from './mock-api.ts'

// Server data is cached: a page opened again shows at once, a change shows on other pages, and sign-out clears it.
test.skip(real, 'needs answers the test can hold back')

const artistId = albums[0].artists[0].id
const artistApi = new RegExp(`^/api/artists/${artistId}$`)

/** Opens a page in the app, as a link does: the cache stays (page.goto would load the app again). */
const open = (page: Page, to: string) => page.evaluate(`history.pushState(null, '', '${to}'); dispatchEvent(new PopStateEvent('popstate'))`)

test('the discography opened again shows at once, then refreshes in the background', async ({ page, server, errors }) => {
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
  await page.getByRole('link', { name: 'See discography' }).click()
  const cards = page.locator('.section.disco').getByRole('link', { name: albums[0].name })
  await expect(cards).toBeVisible()
  await page.goBack()
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()

  // Older than 30 s (marked stale here), and opened again with the answer held back: the cards show from the
  // cache while the page asks the server again in the background.
  await page.evaluate(`import('/src/api/queries.ts').then((m) => m.queryClient.invalidateQueries({ queryKey: ['library'], refetchType: 'none' }))`)
  const held = server.hold(artistApi)
  await page.getByRole('link', { name: 'See discography' }).click()
  await expect(cards).toBeVisible()
  await expect.poll(() => held.requests()).toBe(1)
  await expect(cards).toBeVisible()
  held.release()
  await expect(cards).toBeVisible()
  expect(errors).toEqual([])
})

test('a favourite changed on the album page shows in Favourites', async ({ page, errors }) => {
  await page.goto('/favourites')
  await page.getByRole('button', { name: 'Albums', exact: true }).click()
  await expect(page.getByText('No favourite albums yet.', { exact: false })).toBeVisible()

  await open(page, `/albums/${albums[1].id}`)
  await page.getByRole('button', { name: 'Add to favourites' }).click()
  await expect(page.getByRole('button', { name: 'Remove from favourites' })).toBeVisible()
  await page.goBack()
  await page.getByRole('button', { name: 'Albums', exact: true }).click()
  await expect(page.getByRole('link', { name: albums[1].name })).toBeVisible()

  await page.goForward()
  await page.getByRole('button', { name: 'Remove from favourites' }).click()
  await expect(page.getByRole('button', { name: 'Add to favourites' })).toBeVisible()
  await page.goBack()
  await page.getByRole('button', { name: 'Albums', exact: true }).click()
  await expect(page.getByText('No favourite albums yet.', { exact: false })).toBeVisible()
  expect(errors).toEqual([])
})

test('signing out clears the cached pages', async ({ page, server, errors }) => {
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()

  await open(page, '/settings')
  await page.getByRole('button', { name: 'Sign out' }).click()
  await page.getByRole('textbox', { name: 'Username' }).fill('tester')
  await page.getByRole('textbox', { name: 'Password' }).fill('secret')
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByRole('button', { name: 'Sign out' })).toBeVisible()

  // The artist again, with its answer held back: the skeleton, and no name from the last session.
  const held = server.hold(artistApi)
  await open(page, `/artists/${artistId}`)
  await expect(page.getByRole('progressbar', { name: 'Loading artist' })).toBeVisible()
  await expect(page.getByRole('heading', { name: 'Tidal Lines' })).toHaveCount(0)
  await expect.poll(() => held.requests()).toBeGreaterThan(0)
  held.release()
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
  expect(errors).toEqual([])
})

test('a page that failed says Trying… while Try again runs', async ({ page, server }) => {
  server.fail(artistApi)
  await page.goto(`/artists/${artistId}`)
  const alert = page.getByRole('alert').filter({ hasText: 'Something went wrong.' })
  await expect(alert).toBeVisible()

  const held = server.hold(artistApi)
  await alert.getByRole('button', { name: 'Try again' }).click()
  await expect(alert.getByRole('button', { name: 'Trying…' })).toBeVisible()
  held.release()
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
})

test('a cached page whose refresh fails keeps its content', async ({ page, server }) => {
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
  await page.getByRole('link', { name: 'See discography' }).click()
  const cards = page.locator('.section.disco').getByRole('link', { name: albums[0].name })
  await expect(cards).toBeVisible()
  await page.goBack()
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()

  // Marked stale, then opened again: its background refresh answers 500. The cards stay, with no message.
  await page.evaluate(`import('/src/api/queries.ts').then((m) => m.queryClient.invalidateQueries({ queryKey: ['library'], refetchType: 'none' }))`)
  server.fail(artistApi)
  const failed = page.waitForResponse((r) => artistApi.test(new URL(r.url()).pathname) && r.status() === 500)
  await page.getByRole('link', { name: 'See discography' }).click()
  await failed
  await expect(cards).toBeVisible()
  await expect(page.getByRole('alert')).toHaveCount(0)
})

/** Counts every time an error message (role alert) shows on the page from now on. */
const watchAlerts = (page: Page) => page.evaluate(`window.__alerts = 0; new MutationObserver(() => {
  if (document.querySelector('[role=alert]')) window.__alerts++
}).observe(document.body, { subtree: true, childList: true })`)
const alertsSeen = (page: Page) => page.evaluate(`window.__alerts`)

test('deleting the open playlist goes to Playlists with no error on the way', async ({ page, errors }) => {
  await page.goto(`/playlists/${playlistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Night Drive' })).toBeVisible()
  await watchAlerts(page)
  await page.getByRole('button', { name: 'More options' }).first().click()
  await page.getByRole('menuitem', { name: 'Delete playlist' }).click()
  await page.getByRole('button', { name: 'Delete playlist' }).click()
  await expect(page).toHaveURL(/\/playlists$/)
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect.poll(() => page.evaluate(`import('/src/api/queries.ts').then((m) => m.queryClient.isFetching())`)).toBe(0)
  expect(await alertsSeen(page)).toBe(0)
  // Its data leaves the cache, so it can't show again from there.
  await expect.poll(() => page.evaluate(`import('/src/api/queries.ts').then((m) => m.queryClient.getQueryData(['playlist', '${playlistId}']) === undefined)`)).toBe(true)
  expect(errors).toEqual([])
})

test('a merge from the merged-away artist’s page keeps the page on screen', async ({ page, server }) => {
  await page.goto(`/artists/${artistId}`)
  const heading = page.getByRole('heading', { level: 1, name: 'Tidal Lines' })
  await expect(heading).toBeVisible()
  await watchAlerts(page)

  // The merge is done: the old artist answers 404 from now on, and the app refreshes the library.
  server.fail(artistApi, 404, 100)
  const gone = page.waitForResponse((r) => artistApi.test(new URL(r.url()).pathname) && r.status() === 404)
  await page.evaluate(`import('/src/api/queries.ts').then((m) => m.libraryChanged(['${artistId}']))`)
  await gone
  await expect.poll(() => page.evaluate(`import('/src/api/queries.ts').then((m) => m.queryClient.isFetching())`)).toBe(0)
  await expect(heading).toBeVisible()
  expect(await alertsSeen(page)).toBe(0)
})
