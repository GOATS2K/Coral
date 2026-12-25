import type { Page } from '@playwright/test'
import { albums, expect, playlistId, real, test } from './mock-api.ts'
import type { MockServer } from './mock-api.ts'

// Removing a music folder in Settings, and what its tracks look like in playlists and in Favourites meanwhile.
test.skip(real, 'sets the folders and playlists itself')

const id = '00000000-0000-4000-8000-0000000000f1'
const folder: MockServer['folders'][number] = {
  id, path: '/music', trackCount: 596, lastScan: '2026-12-10T12:00:00Z', albumsWithoutName: 'FolderName', scanHeld: false, removing: false,
}
const why = 'The music folder this track belongs to is gone.'

async function question(page: Page, server: MockServer) {
  server.folders = [folder]
  await page.goto('/settings/folders')
  await page.getByRole('button', { name: /\/music/ }).click()
  await page.getByRole('dialog', { name: 'Music folder' }).getByRole('button', { name: 'Remove folder' }).click()
  return page.getByRole('dialog', { name: 'Remove this folder?' })
}

test('removing a folder asks first, with what goes, and then the row follows it', async ({ page, server }) => {
  const dialog = await question(page, server)
  await expect(dialog).toContainText('596 tracks and 31 albums leave Coral. In playlists the tracks stay, greyed out. The files stay on the disk.')
  await expect(dialog).toContainText('Everything comes back when you add the folder again.')
  await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused()
  // Esc goes back to "Music folder". Nothing was removed.
  await page.keyboard.press('Escape')
  await page.getByRole('dialog', { name: 'Music folder' }).getByRole('button', { name: 'Remove folder' }).click()
  expect(server.folders[0].removing).toBe(false)

  await dialog.getByRole('button', { name: 'Remove', exact: true }).click()
  await expect(dialog).toHaveCount(0)
  const row = page.locator('.set-row', { hasText: '/music' })
  await expect(row).toContainText('Removing')
  await expect(page.getByRole('button', { name: /\/music/ })).toHaveCount(0)
  server.folders = []
  await expect(row).toHaveCount(0)
})

test('one track, no tracks, and a failure', async ({ page, server }) => {
  server.removal = { tracks: 1, albums: 0 }
  let dialog = await question(page, server)
  await expect(dialog).toContainText('1 track leaves Coral. In playlists the track stays, greyed out. The files stay on the disk.')
  server.removal = { tracks: 0, albums: 0 }
  dialog = await question(page, server)
  await expect(dialog.locator('.dlg-body')).toHaveText(['The files stay on the disk.'])
  server.folders = []
  await dialog.getByRole('button', { name: 'Remove', exact: true }).click()
  await expect(dialog.getByRole('alert')).toHaveText('Coral doesn’t have this music folder.')
})

/** "Night Drive" with the tracks at these places gone. The last one's file alone is. */
async function withGone(page: Page, gone: number[], positions = [0, 1, 2]) {
  const tracks = albums[0].tracks.slice(0, 3)
  const entry = (i: number) => ({ id: `00000000-0000-4000-8000-0000000e000${i}`, position: positions[i], addedAt: '2026-12-10T12:00:00Z' })
  const removed: string[] = []
  const list = () => {
    const at = tracks.map((track, i) => ({ track, i, ...entry(i) })).filter((e) => !removed.includes(e.id))
    const playable = at.filter((e) => !gone.includes(e.i))
    return {
      id: playlistId, name: 'Night Drive', description: '', artworks: [], createdAt: '2026-12-10T12:00:00Z', updatedAt: '2026-12-10T12:00:00Z',
      trackCount: playable.length, durationInSeconds: playable.reduce((n, e) => n + e.track.durationInSeconds, 0),
      tracks: playable.map(({ track, i }) => ({ ...entry(i), track })),
      gone: at.filter((e) => gone.includes(e.i)).map(({ track, i }) => ({
        ...entry(i), trackId: track.id, title: track.title, artist: 'Reef', durationInSeconds: track.durationInSeconds, fileGone: i === 2,
      })),
    }
  }
  await page.route(/\/api\/(playlists\/[^/]+|favorites\/tracks)$/, (r) => r.fulfill({ json: list() }))
  await page.route(/\/api\/playlists\/[^/]+\/tracks\/[^/]+$/, (r) => { removed.push(r.request().url().split('/').at(-1)!); return r.fulfill({ json: list() }) })
  await page.route(/\/api\/favorites\/tracks\/[^/]+$/, (r) => { removed.push(entry(tracks.findIndex((t) => r.request().url().endsWith(t.id))).id); return r.fulfill({ status: 204 }) })
  return tracks
}

test('a track that is gone keeps its place, greyed, and playing skips it', async ({ page, isMobile }) => {
  const tracks = await withGone(page, [1, 2])
  await page.goto(`/playlists/${playlistId}`)
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(3)
  await expect(page.locator('.hero .details')).toHaveText(/3 tracks/)
  const row = page.locator('.gone .tr').first()
  await expect(rows.nth(1)).toHaveAccessibleName(tracks[1].title)
  await expect(row).toHaveAccessibleDescription(new RegExp(why))
  await expect(row).toContainText('Reef')
  await expect(row.locator('.t')).toHaveCSS('opacity', '0.4')
  if (isMobile) {
    await row.locator('.t').tap()
    await expect(page.getByRole('status').filter({ hasText: why })).toBeVisible()
  } else {
    await row.hover()
    await expect(page.locator('.tip')).toHaveText(why)
    await page.locator('.gone .tr').nth(1).hover()
    await expect(page.locator('.tip')).toHaveText('This track’s file is gone.')
    await row.dblclick()
  }
  await expect(page.locator('.tr.playing')).toHaveCount(0)

  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  await expect(page.locator('.tr.playing')).toHaveAccessibleName(tracks[0].title)
  if (isMobile) await row.getByRole('button', { name: /^More options/ }).click()
  else await row.click({ button: 'right' })
  await expect(page.getByRole('menuitem')).toHaveText(['Remove from playlist'])
  await page.getByRole('menuitem').click()
  await expect(rows).toHaveCount(2)
})

test('a greyed row keeps its place when positions have gaps', async ({ page }) => {
  // Older servers left the gap of a deleted row
  const tracks = await withGone(page, [1], [0, 5, 6])
  for (const path of [`/playlists/${playlistId}`, '/favourites']) {
    await page.goto(path)
    const rows = page.locator('.tracks .tr')
    await expect(rows).toHaveCount(3)
    for (const [i, t] of tracks.entries()) await expect(rows.nth(i)).toHaveAccessibleName(t.title)
  }
})

test('Next goes past a greyed row', async ({ page, isMobile }) => {
  test.skip(isMobile, 'the player bar has no Next on a phone')
  const tracks = await withGone(page, [1])
  await page.goto(`/playlists/${playlistId}`)
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  await expect(page.locator('.tr.playing')).toHaveAccessibleName(tracks[0].title)
  await page.locator('.player').getByRole('button', { name: 'Next track' }).click()
  await expect(page.locator('.tr.playing')).toHaveAccessibleName(tracks[2].title)
})

test('a playlist with only greyed rows shows them, and Play is off', async ({ page }) => {
  await withGone(page, [0, 1, 2])
  await page.goto(`/playlists/${playlistId}`)
  await expect(page.locator('.gone .tr')).toHaveCount(3)
  await expect(page.getByText('Add music')).toHaveCount(0)
  await expect(page.locator('.hero').getByRole('button', { name: 'Play', exact: true })).toBeDisabled()
  await expect(page.locator('.hero').getByRole('button', { name: 'Shuffle' })).toBeDisabled()
})

test('Favourites shows them too, and one can be removed', async ({ page, isMobile }) => {
  await withGone(page, [0, 1, 2])
  await page.goto('/favourites')
  const gone = page.locator('.gone .tr')
  await expect(gone).toHaveCount(3)
  await expect(page.locator('.play-shuffle').getByRole('button', { name: 'Play' })).toBeDisabled()
  if (isMobile) await gone.first().getByRole('button', { name: /^More options/ }).click()
  else await gone.first().click({ button: 'right' })
  await page.getByRole('menuitem', { name: 'Remove from favourites' }).click()
  await expect(gone).toHaveCount(2)
})
