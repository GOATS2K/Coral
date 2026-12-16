import type { Locator, Page } from '@playwright/test'
import { albums, expect, playlistId, real, test } from './mock-api.ts'

// Add to playlist on the open playlist's page: the toast, the new row and the count show at once, and Undo takes it out.
test.skip(real, 'needs the mocked playlist')

const first = albums[0].tracks[0].title

/** Opens a track row's menu: the ··· on a phone, a right-click on a desktop (the ··· shows only on hover). */
async function openRowMenu(page: Page, row: Locator, isMobile: boolean) {
  if (isMobile) await row.getByRole('button', { name: /^More options/ }).click()
  else await row.click({ button: 'right' })
  await expect(page.getByRole('menu').first()).toBeVisible()
}

async function addTo(page: Page, name: string) {
  await page.getByRole('menuitem', { name: 'Add to playlist' }).click()
  await page.getByRole('menuitem', { name }).click()
}

test('adding from the playlist’s own row shows at once, and Undo takes it out', async ({ page, isMobile, errors }) => {
  await page.goto(`/playlists/${playlistId}`)
  const rows = page.locator('.tracks .tr')
  const details = page.locator('.hero .details')
  await expect(rows).toHaveCount(1)
  await expect(details).toHaveText(/1 track/)

  // The same track again: a second entry.
  await openRowMenu(page, rows.first(), isMobile)
  await addTo(page, 'Night Drive')
  const toast = page.getByRole('status').filter({ hasText: 'Added to Night Drive' })
  await expect(toast).toBeVisible()
  await expect(rows).toHaveCount(2)
  await expect(rows.nth(1)).toHaveAccessibleName(first)
  await expect(details).toHaveText(/2 tracks/)

  // Undo takes out the new entry only, though the track was there already.
  await toast.getByRole('button', { name: 'Undo' }).click()
  await expect(rows).toHaveCount(1)
  await expect(details).toHaveText(/1 track/)
  expect(errors).toEqual([])
})

test('adding from the player bar shows on the open playlist', async ({ page, isMobile }) => {
  test.skip(isMobile, 'the phone’s mini player has no menu')
  await page.goto(`/playlists/${playlistId}`)
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(1)
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  const player = page.getByRole('region', { name: 'Player' })
  await player.getByRole('button', { name: `More options for ${first}` }).click()
  await addTo(page, 'Night Drive')
  await expect(page.getByRole('status').filter({ hasText: 'Added to Night Drive' })).toBeVisible()
  await expect(rows).toHaveCount(2)
  await expect(page.locator('.hero .details')).toHaveText(/2 tracks/)
})
