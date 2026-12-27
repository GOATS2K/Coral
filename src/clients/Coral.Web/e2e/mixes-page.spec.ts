import type { Page } from '@playwright/test'
import { expect, mixOf, mixTrack, real, test, tune, tuneTracks } from './mock-api.ts'

// The Mixes page: its order, Find, the tracklist filter, and what a row and its menu do.
test.skip(real, 'needs the fake mixes')

const other = (n: number, title: string, added: string, seconds: number) => ({
  ...mixTrack, id: `00000000-0000-4000-8000-0000000ace0${n}`, title, durationInSeconds: seconds,
  album: { ...mixTrack.album, id: `00000000-0000-4000-8000-0000000acf0${n}`, createdAt: added },
})
const longest = other(1, 'Harbour Radio 014', '2020-01-01T00:00:00Z', 7600)
const newest = other(2, 'Winter Sessions', '2030-01-01T00:00:00Z', 5000)

const rows = (page: Page) => page.locator('.mix-rows .tr')
const titles = (page: Page) => rows(page).locator('.t b')

test.beforeEach(({ server }) => { server.mixes = [longest, newest, mixTrack] })

test('newest first, longest from the sort menu, and Find', async ({ page }) => {
  await page.goto('/mixes')
  await expect(titles(page)).toHaveText([newest.title, mixTrack.title, longest.title])
  await expect(async () => {
    await page.getByRole('button', { name: /sort/i }).first().click()
    await page.getByRole('menuitemradio', { name: 'Longest' }).or(page.getByRole('menuitem', { name: 'Longest' })).click({ timeout: 1000 })
  }).toPass()
  await expect(titles(page)).toHaveText([longest.title, newest.title, mixTrack.title])
  await page.getByLabel('Find in mixes').fill('winter')
  await expect(titles(page)).toHaveText([newest.title])
})

test('a row says how many tracks are known, or makes a tracklist', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: tuneTracks[0] }), tune(300)])
  await page.goto('/mixes')
  await expect(rows(page).filter({ hasText: mixTrack.title })).toContainText('1 of 2 tracks known')
  await page.getByRole('button', { name: 'With a tracklist' }).click()
  await expect(titles(page)).toHaveText([mixTrack.title])
  await page.getByRole('button', { name: 'All', exact: true }).click()
  await rows(page).filter({ hasText: newest.title }).getByRole('button', { name: 'Make a tracklist' }).click()
  await expect(page).toHaveURL(`/mixes/${newest.id}`)
})

test('Remove from Mixes, with Undo', async ({ page }) => {
  await page.goto('/mixes')
  await expect(async () => {
    await rows(page).filter({ hasText: mixTrack.title }).focus()
    await page.keyboard.press('Shift+F10')
    await page.getByRole('menuitem', { name: 'Remove from Mixes' }).click({ timeout: 1000 })
  }).toPass()
  await expect(titles(page)).toHaveText([newest.title, longest.title])
  await page.getByRole('status').getByRole('button', { name: 'Undo' }).click()
  await expect(titles(page)).toHaveCount(3)
})

test('the spinner turns while Coral looks', async ({ page, server }) => {
  server.mix = mixOf([], { state: 'Searching' })
  await page.goto(`/mixes/${mixTrack.id}`)
  const spinner = page.locator('.spinner').first()
  await expect(spinner).toBeVisible()
  expect(await spinner.evaluate((el) => el.getAnimations().map((a) => a.playState))).toEqual(['running'])
})

test('the artist in the mix’s header opens the artist', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: tuneTracks[0] })])
  await page.goto(`/mixes/${mixTrack.id}`)
  await page.locator('.meta .by').getByRole('link', { name: mixTrack.artists[0].name }).click()
  await expect(page).toHaveURL(`/artists/${mixTrack.artists[0].id}`)
})
