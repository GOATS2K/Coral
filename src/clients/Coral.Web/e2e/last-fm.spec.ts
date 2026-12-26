import type { Page } from '@playwright/test'
import { expect, lastFmPage, real, test } from './mock-api.ts'

// Settings › Last.fm: connect through Last.fm's page, the offer of the last 14 days, disconnect.

test.beforeEach(async ({ context }) => {
  test.skip(real, 'needs a Last.fm account')
  await context.route('https://www.last.fm/**', (r) => r.fulfill({ contentType: 'text/html', body: '<title>Allow Coral</title>' }))
})

const card = (page: Page) => page.locator('.set-group').filter({ has: page.getByRole('heading', { name: 'Last.fm' }) })
const button = (page: Page, name: string) => card(page).getByRole('button', { name, exact: true })

test('no card without a Last.fm key', async ({ page }) => {
  await page.goto('/settings')
  await expect(page.getByRole('heading', { name: 'About' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('connects through Last.fm’s page, sends the last 14 days, and disconnects', { tag: '@firefox' }, async ({ page, context, server }) => {
  server.lastFm = { state: 'NotConnected', recentDays: 14 }
  await page.goto('/settings')
  await expect(card(page)).toContainText('Coral can send the tracks you play to Last.fm.')

  const opened = context.waitForEvent('page')
  await button(page, 'Connect').click()
  const tab = await opened
  await expect(tab).toHaveURL(lastFmPage)
  await expect(tab).toHaveTitle('Allow Coral')
  expect(await tab.evaluate(() => window.opener === null)).toBe(true)
  await tab.close()
  await expect(card(page)).toContainText('Waiting for Last.fm')

  // The user allowed Coral: the card shows it by itself.
  server.lastFm = { state: 'Connected', username: 'kiruna_music', recentPlays: 86, recentDays: 14 }
  await expect(card(page)).toContainText('kiruna_music')
  await expect(card(page)).toContainText('Send the last 14 days')
  await expect(card(page)).toContainText('86 plays. Last.fm shows a play twice if another app sent it too.')
  await button(page, 'Send').click()
  await expect(card(page)).not.toContainText('Send the last 14 days')
  expect(server.lastFmAnswers).toEqual([true])

  await button(page, 'Disconnect').click()
  await expect(card(page)).toContainText('Not connected')
})

test('skips the offer, and shows none without plays', async ({ page, server }) => {
  server.lastFm = { state: 'Connected', username: 'kiruna_music', recentPlays: 1, recentDays: 14 }
  await page.goto('/settings')
  await expect(card(page)).toContainText('1 play. ')
  await button(page, 'Skip').click()
  await expect(card(page)).not.toContainText('Send the last 14 days')
  expect(server.lastFmAnswers).toEqual([false])

  server.lastFm = { state: 'Connected', username: 'kiruna_music', recentPlays: 0, recentDays: 14 }
  await page.reload()
  await expect(card(page)).toContainText('kiruna_music')
  await expect(card(page)).not.toContainText('Send the last 14 days')
})

test('cancels, and shows when Last.fm can’t be reached', async ({ page, context, server }) => {
  server.lastFm = { state: 'Waiting', recentDays: 14 }
  await page.goto('/settings')
  await expect(card(page)).toContainText('Allow Coral on the Last.fm page.')
  await button(page, 'Cancel').click()
  await expect(card(page)).toContainText('Not connected')

  server.lastFmAway = true
  await button(page, 'Connect').click()
  await expect(card(page).getByRole('alert')).toHaveText('Couldn’t reach Last.fm. Try again.')
  await expect.poll(() => context.pages().length).toBe(1)
  // Coral itself is there: no offline card.
  await expect(page.locator('.offline-card')).toHaveCount(0)

  server.lastFmAway = false
  await button(page, 'Connect').click()
  await expect(card(page)).toContainText('Waiting for Last.fm')
})

test('no longer connected', async ({ page, server }) => {
  server.lastFm = { state: 'Disconnected', username: 'kiruna_music', recentDays: 14 }
  await page.goto('/settings')
  await expect(card(page)).toContainText('No longer connected')
  await expect(card(page).getByRole('alert')).toHaveText('Connect again to send your plays.')
  await expect(button(page, 'Connect')).toBeEnabled()
})
