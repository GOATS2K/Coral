/// <reference lib="dom" />
import type { Page, Route } from '@playwright/test'
import { expect, real, test } from './mock-api.ts'

// Sign out with a server that is slow, silent, gone or answers an error: the sign-in page shows after 2 s at the
// latest, and nothing signs in again by itself. The page's clock is a fake one, so no test waits 2 s.

test.beforeEach(() => test.skip(real, 'mocked server answers'))

const signOut = (page: Page) => page.locator('.card-button', { hasText: 'Sign out' })
const username = (page: Page) => page.getByRole('textbox', { name: 'Username' })

/** Takes the logouts and never answers them; the test may answer one later. */
async function silentLogout(page: Page) {
  const held: Route[] = []
  await page.route((u) => u.pathname === '/api/Auth/logout', (r) => { held.push(r) })
  return held
}

async function openSettings(page: Page) {
  await page.clock.install()
  await page.goto('/settings')
  await expect(signOut(page)).toBeVisible()
  await page.clock.pauseAt(await page.evaluate(() => Date.now() + 2000))
}

async function signIn(page: Page) {
  await username(page).fill('jp')
  await page.getByRole('textbox', { name: 'Password' }).fill('password')
  await page.getByRole('button', { name: 'Sign in' }).click()
}

test('a silent server: the sign-in page shows after 2 s, and a second click does nothing', async ({ page }) => {
  const logouts = await silentLogout(page)
  await openSettings(page)
  await signOut(page).click()
  await expect.poll(() => logouts.length).toBe(1)
  await signOut(page).click()
  await page.clock.runFor(1900)
  await expect(signOut(page)).toBeVisible()
  await page.clock.runFor(100)
  await expect(username(page)).toBeVisible()
  expect(logouts).toHaveLength(1)
})

test('a silent server: a play that can’t be reported doesn’t add to the 2 s', async ({ page }) => {
  const logouts = await silentLogout(page)
  await openSettings(page)
  // A play whose report never ends: finishPlay gives up after 1 s, then the logout goes out.
  await page.evaluate(async () => {
    const { Plays } = await import('/src/player/plays.ts') as unknown as { Plays: { prototype: { end: () => Promise<void> } } }
    Plays.prototype.end = () => new Promise<void>(() => {})
  })
  await signOut(page).click()
  await page.clock.runFor(900)
  expect(logouts).toHaveLength(0)
  await page.clock.runFor(100)
  await expect.poll(() => logouts.length).toBe(1)
  await page.clock.runFor(1000)
  await expect(username(page)).toBeVisible()
})

test('a silent server: a reload stays on the sign-in page and asks for the sign-out again', async ({ page }) => {
  const logouts = await silentLogout(page)
  await openSettings(page)
  await signOut(page).click()
  await expect.poll(() => logouts.length).toBe(1)
  // In the middle of the wait. The server still takes the cookie: status answers isAuthenticated.
  await page.reload()
  await expect(username(page)).toBeVisible()
  await expect.poll(() => logouts.length).toBeGreaterThan(1)
})

test('a late answer to the sign-out leaves a new sign-in alone', async ({ page }) => {
  const logouts = await silentLogout(page)
  const devices: Route[] = []
  await page.route((u) => u.pathname === '/api/Devices', (r) => { devices.push(r) })
  await openSettings(page)
  await expect.poll(() => devices.length).toBeGreaterThan(0)
  const old = [...devices]
  const dropped = page.waitForEvent('requestfailed', (r) => r.url().endsWith('/api/Auth/logout'))
  await signOut(page).click()
  await expect.poll(() => logouts.length).toBe(1)
  await page.clock.runFor(2000)
  await signIn(page)
  // The page stopped listening to the logout, so its Set-Cookie can't clear the new session's cookie.
  await dropped
  await expect(signOut(page)).toBeVisible()
  // The old session's other requests end with a 401.
  const answered = page.waitForResponse((r) => r.url().endsWith('/api/Devices') && r.status() === 401)
  for (const r of old) await r.fulfill({ status: 401, json: { error: 'This session has ended. Sign in again.' } })
  await answered
  await page.clock.runFor(3000)
  await expect(signOut(page)).toBeVisible()
  await page.reload()
  await expect(signOut(page)).toBeVisible()
})

for (const [name, answer] of [
  ['answers', (r) => r.fulfill({ status: 204 })],
  ['answers an error', (r) => r.fulfill({ status: 500, json: { error: 'Something went wrong.' } })],
  ['is gone', (r) => r.abort('connectionrefused')],
] satisfies [string, (r: Route) => Promise<void>][]) {
  test(`the sign-in page shows at once when the server ${name}`, async ({ page }) => {
    await page.route((u) => u.pathname === '/api/Auth/logout', answer)
    await openSettings(page)
    await signOut(page).click()
    // The clock stands still: no part of the 2 s has passed.
    await expect(username(page)).toBeVisible()
    await page.reload()
    await expect(username(page)).toBeVisible()
  })
}
