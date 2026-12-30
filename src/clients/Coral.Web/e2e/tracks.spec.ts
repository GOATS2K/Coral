import type { Page } from '@playwright/test'
import { albums, expect, libraryTracks, real, shuffleList, test, trackList } from './mock-api.ts'

// Task 466: Tracks in the sidebar, a paged Tracks page, and Shuffle and rows that go on past what is loaded.
test.skip(real, 'needs the mocked 1,210-track library')

type Entry = { key: string; track: { id: string } }

/** The queue's track ids and the playing index, from the app's own store. */
async function queue(page: Page) {
  return page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const { store } = (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral
    return { ids: (store.get(atoms.queueAtom) as Entry[]).map((e) => e.track.id), index: store.get(atoms.indexAtom) as number }
  })
}

test('the sidebar has Tracks, and Playlists has the Tracks card only on phones', async ({ page, isMobile, errors }) => {
  await page.goto('/playlists')
  const card = page.locator('.lib-tile.narrow-tile[href="/tracks"]')
  if (isMobile) {
    await expect(card).toBeVisible()
    await card.click()
    await expect(page).toHaveURL(/\/tracks$/)
  } else {
    await expect(page.getByRole('link', { name: 'Recently played' }).first()).toBeVisible()
    await expect(card).toBeHidden()
    const row = page.getByRole('navigation', { name: 'Library' }).getByRole('link', { name: 'Tracks', exact: true })
    await row.click()
    await expect(page).toHaveURL(/\/tracks$/)
    await expect(row).toHaveAttribute('aria-current', 'page')
  }
  await expect(page.locator('.count')).toHaveText(`${libraryTracks.length.toLocaleString('en-GB')} tracks`)
  expect(errors).toEqual([])
})

test('the page loads 200 rows, and more as it scrolls', { tag: '@firefox' }, async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await expect(rows.first()).toHaveAccessibleName(trackList()[0].title)
  await rows.last().scrollIntoViewIfNeeded()
  await expect(rows).toHaveCount(400)
  await expect(rows.nth(399)).toHaveAccessibleName(trackList()[399].title)
  expect(errors).toEqual([])
})

test('Shuffle plays 500 random tracks, with no long tracks, in another order each time', async ({ page, errors }) => {
  await page.goto('/tracks')
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(500)
  const first = (await queue(page)).ids
  expect(new Set(first).size).toBe(500)
  const eligible = new Set(shuffleList().map((t) => t.id))
  expect(first.every((id) => eligible.has(id))).toBe(true)
  expect(first).not.toEqual(shuffleList().slice(0, 500).map((t) => t.id))

  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(async () => (await queue(page)).ids).not.toEqual(first)
  expect(errors).toEqual([])
})

test('Shuffle with Find text plays exactly the tracks shown, the long one too', async ({ page, errors }) => {
  await page.goto('/tracks')
  await page.getByRole('searchbox', { name: 'Find in tracks' }).fill('salt')
  const shown = trackList('salt')
  await expect(page.locator('.tracks .tr').first()).toHaveAccessibleName(shown[0].title)
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(shown.length)
  expect([...(await queue(page)).ids].sort()).toEqual(shown.map((t) => t.id).sort())
  expect(shown.some((t) => t.title === 'Long mix')).toBe(true)
  expect(errors).toEqual([])
})

test('a row plays the next 500 of the list from there, past the loaded rows, with 100 before it for Previous', async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await rows.nth(150).getByRole('button', { name: `Play ${trackList()[150].title}` }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(600)
  expect(await queue(page)).toEqual({ ids: trackList().slice(50, 650).map((t) => t.id), index: 100 })
  expect(errors).toEqual([])
})

test('Play starts at the first row', async ({ page, errors }) => {
  await page.goto('/tracks')
  await expect(page.locator('.tracks .tr')).toHaveCount(200)
  await page.locator('.play-shuffle').getByRole('button', { name: 'Play' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(500)
  expect(await queue(page)).toEqual({ ids: trackList().slice(0, 500).map((t) => t.id), index: 0 })
  expect(errors).toEqual([])
})

test('Shuffle that gets a server error says so', async ({ page }) => {
  await page.route((u) => u.pathname === '/api/tracks/shuffle', (r) => r.fulfill({ status: 500, json: { error: 'Broken' } }))
  await page.goto('/tracks')
  await expect(page.locator('.tracks .tr')).toHaveCount(200)
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Can’t shuffle. Try again.' })).toBeVisible()
})

/** Plays an album's tracks through the engine, as an album page does. */
async function playAlbum(page: Page, tracks: unknown[]) {
  await page.evaluate(async (t) => {
    const m = await import('/src/player/engine.ts') as unknown as { playTracks: (t: unknown[], i: number, c: unknown) => void }
    m.playTracks(t, 0, { kind: 'album', id: 'album' })
  }, tracks)
}

/** Lets the page run the answers it already has (two frames), before the queue is read. */
const settle = (page: Page) => page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))))

test('an album started while a row’s tracks load keeps its own queue', async ({ page, server, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  const next = server.hold(/^\/api\/tracks\/page$/)
  await rows.nth(0).getByRole('button', { name: `Play ${trackList()[0].title}` }).click()
  await expect.poll(() => next.requests()).toBe(1)
  const album = albums[1].tracks
  await playAlbum(page, album)
  const answer = page.waitForResponse((r) => r.url().includes('/api/tracks/page'))
  next.release()
  await answer
  await settle(page)
  expect((await queue(page)).ids).toEqual(album.map((t) => t.id))
  expect(errors).toEqual([])
})

test('an album started while Shuffle starts wins', async ({ page, server, errors }) => {
  await page.goto('/tracks')
  await expect(page.locator('.tracks .tr')).toHaveCount(200)
  const first = server.hold(/^\/api\/tracks\/shuffle$/)
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(() => first.requests()).toBe(1)
  const album = albums[2].tracks
  await playAlbum(page, album)
  const answer = page.waitForResponse((r) => r.url().includes('/api/tracks/shuffle'))
  first.release()
  await answer
  await settle(page)
  expect((await queue(page)).ids).toEqual(album.map((t) => t.id))
  expect(errors).toEqual([])
})

test('with shuffle on, a row plays first and then its 500 in random order', async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await page.evaluate(async () => (await import('/src/player/engine.ts') as unknown as { setShuffle: (on: boolean) => void }).setShuffle(true))
  await rows.nth(2).getByRole('button', { name: `Play ${trackList()[2].title}` }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(502)
  const ids = (await queue(page)).ids
  const from = trackList().slice(0, 502).map((t) => t.id)
  expect(ids[0]).toBe(from[2])
  expect([...ids].sort()).toEqual([...from].sort())
  expect(ids).not.toEqual(from)
  expect(errors).toEqual([])
})

test('start from a track: its card, the tracks in the keys that mix, and all tracks again', async ({ page, errors }) => {
  const asked: URLSearchParams[] = []
  page.on('request', (r) => { const u = new URL(r.url()); if (u.pathname === '/api/tracks/page') asked.push(u.searchParams) })
  await page.goto('/tracks')
  await page.getByRole('button', { name: 'Start from a track' }).click()
  await page.getByRole('searchbox', { name: 'Find a track' }).fill('low tide 1')
  await page.locator('.start-list').getByRole('button', { name: /Low Tide 1/ }).click()

  const card = page.getByRole('region', { name: 'Tracks that mix with Low Tide 1' })
  await expect(card.getByRole('group', { name: 'Key' }).getByRole('button')).toHaveText(['7A', '8A', '9A', '10A', '8B', 'Any'])
  await expect(page.locator('.count')).toHaveText('400 tracks')
  const last = asked.at(-1)!
  expect(last.get('sort')).toBe('Alike')
  expect(last.getAll('keys').sort()).toEqual(['10A', '7A', '8A', '8B', '9A'])
  expect(Number(last.get('bpmFrom'))).toBeCloseTo(167.2, 1)

  await card.getByRole('button', { name: '8A' }).click()
  await expect(page.getByText('No tracks match.')).toBeVisible()
  await card.getByRole('button', { name: 'Show all tracks' }).click()
  await expect(page.locator('.count')).toHaveText(`${libraryTracks.length.toLocaleString('en-GB')} tracks`)

  // Without a track: a key from the dropdown
  await page.getByRole('button', { name: 'Key', exact: true }).click()
  await page.locator('.key-list').getByRole('button', { name: /^8A/ }).click()
  await expect(page.getByRole('button', { name: '8A', exact: true })).toBeVisible()
  await expect(page.locator('.count')).toHaveText('401 tracks')
  expect(errors).toEqual([])
})
