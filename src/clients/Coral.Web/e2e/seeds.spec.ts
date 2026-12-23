import type { Page } from '@playwright/test'
import { albums, expect, playlistId, real, suggestions, test } from './mock-api.ts'

// Recommendations learn from listened time (docs/plans/399-recommendations-learn-from-listened-time.md): a play
// started from a recommendation sends its seed with POST api/history/plays. More like this and a radio send the
// seed track, a playlist suggestion sends the playlist. Like and Dislike are gone.
test.skip(real, 'needs the mocked recommendations')

const lowTide = albums[0]
const saltMarsh = albums[1].tracks

type Post = { trackId?: string; playlistId?: string | null; seedTrackId?: string | null; seedPlaylistId?: string | null }

/** Records the body of every play the page logs. */
function watchPosts(page: Page) {
  const posts: Post[] = []
  page.on('request', (r) => {
    if (r.method() === 'POST' && new URL(r.url()).pathname === '/api/history/plays') posts.push(r.postDataJSON() as Post)
  })
  return posts
}

const seedsOf = (posts: Post[]) =>
  posts.map((p) => ({ trackId: p.trackId, seedTrackId: p.seedTrackId ?? null, seedPlaylistId: p.seedPlaylistId ?? null }))

test('a More like this play sends its seed track; the album play sends none', async ({ page, isMobile, errors }) => {
  const posts = watchPosts(page)
  await page.route((u) => /^\/api\/tracks\/[^/]+\/recommendations$/.test(u.pathname), (r) => r.fulfill({ json: saltMarsh }))
  await page.goto(`/albums/${lowTide.id}`)
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await expect(player.getByRole('button', { name: 'Pause' })).toBeVisible()
  // Logged once its audio starts, after Pause shows. A track left before that is no play.
  await expect.poll(() => posts.length).toBe(1)
  if (isMobile) {
    await player.getByRole('link', { name: /Low Tide 1/ }).click()
    await expect(page.locator('.npp')).toBeVisible()
  } else {
    await player.getByRole('button', { name: 'Up next' }).click()
  }
  const list = page.locator(isMobile ? '.npp' : '.np')
  await list.getByRole('listitem', { name: 'Salt Marsh 2' }).getByRole('button', { name: 'Play Salt Marsh 2' }).click()

  await expect.poll(() => seedsOf(posts)).toEqual([
    { trackId: lowTide.tracks[0].id, seedTrackId: null, seedPlaylistId: null },
    { trackId: saltMarsh[1].id, seedTrackId: lowTide.tracks[0].id, seedPlaylistId: null },
  ])
  await expect(page.getByRole('button', { name: 'Like', exact: true })).toHaveCount(0)
  await expect(page.getByRole('button', { name: 'Dislike', exact: true })).toHaveCount(0)
  expect(errors).toEqual([])
})

test('a radio sends its seed track from the second track on', async ({ page, isMobile, errors }) => {
  const posts = watchPosts(page)
  const seed = lowTide.tracks[0]
  await page.route((u) => /^\/api\/tracks\/[^/]+\/radio$/.test(u.pathname), (r) => r.fulfill({ json: [seed, ...saltMarsh] }))
  await page.goto(`/albums/${lowTide.id}`)
  // Start radio from the first row's menu: the ··· on a phone, a right-click on a desktop (the ··· shows on hover)
  const row = page.getByRole('listitem', { name: seed.title }).first()
  const item = page.getByRole('menuitem', { name: 'Start radio' })
  await expect(async () => {
    if (!await item.isVisible()) {
      if (isMobile) await row.getByRole('button', { name: `More options for ${seed.title}` }).click()
      else await row.click({ button: 'right' })
    }
    await expect(item).toBeVisible({ timeout: 1000 })
  }).toPass()
  await page.getByRole('menuitem', { name: 'Start radio' }).click()
  await expect.poll(() => seedsOf(posts).length).toBe(1)
  await page.getByRole('button', { name: 'Next' }).filter({ visible: true }).first().click()

  await expect.poll(() => seedsOf(posts)).toEqual([
    { trackId: seed.id, seedTrackId: null, seedPlaylistId: null },
    { trackId: saltMarsh[0].id, seedTrackId: seed.id, seedPlaylistId: null },
  ])
  expect(errors).toEqual([])
})

test('a playlist suggestion sends the playlist as its seed', async ({ page, errors }) => {
  const posts = watchPosts(page)
  await page.route((u) => u.pathname === `/api/playlists/${playlistId}/recommendations`, (r) => r.fulfill({ json: suggestions }))
  await page.goto(`/playlists/${playlistId}`)
  const row = page.locator('section.recs .tr').first()
  await expect(row).toHaveAccessibleName('Suggestion 1')
  await row.click()

  await expect.poll(() => seedsOf(posts)).toEqual([
    { trackId: suggestions[0].id, seedTrackId: null, seedPlaylistId: playlistId },
  ])
  expect(errors).toEqual([])
})
