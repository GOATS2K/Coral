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

async function playIndex(page: Page, index: number) {
  await page.evaluate(async (i) => {
    const m = await import('/src/player/engine.ts') as unknown as { playIndex: (i: number) => void }
    m.playIndex(i)
  }, index)
}

test('the sidebar has Tracks, and Playlists keeps the Tracks card only without it', async ({ page, isMobile, errors }) => {
  await page.goto('/playlists')
  const card = page.locator('.lib-tile.tracks-tile')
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

test('the page loads 200 rows, and more as it scrolls', async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await expect(rows.first()).toHaveAccessibleName(trackList()[0].title)
  await rows.last().scrollIntoViewIfNeeded()
  await expect(rows).toHaveCount(400)
  await expect(rows.nth(399)).toHaveAccessibleName(trackList()[399].title)
  expect(errors).toEqual([])
})

test('Shuffle plays at once, holds 500 ahead and tops up, with no long tracks', async ({ page, errors }) => {
  await page.goto('/tracks')
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(501)
  const first = await queue(page)
  expect(new Set(first.ids).size).toBe(501)
  const eligible = new Set(shuffleList().map((t) => t.id))
  expect(first.ids.every((id) => eligible.has(id))).toBe(true)
  expect(first.ids).not.toEqual(shuffleList().slice(0, 501).map((t) => t.id))

  // 60 on: fewer than 450 ahead, so it fills back to 500 after the playing one.
  await playIndex(page, 60)
  await expect.poll(async () => (await queue(page)).ids.length).toBe(561)
  const later = await queue(page)
  expect(later.ids.slice(0, 501)).toEqual(first.ids)
  expect(new Set(later.ids).size).toBe(561)

  // Another Shuffle: another order.
  await page.locator('.play-shuffle').getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(501)
  expect((await queue(page)).ids).not.toEqual(first.ids)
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

test('a row plays from there on through the whole list, past the loaded rows', async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await rows.nth(2).getByRole('button', { name: `Play ${trackList()[2].title}` }).click()
  const list = trackList().map((t) => t.id)
  await expect.poll(async () => (await queue(page)).ids.length).toBe(501)
  expect((await queue(page)).ids).toEqual(list.slice(2, 503))
  expect(errors).toEqual([])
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

test('an album started while the next page loads keeps its own queue', async ({ page, server, errors }) => {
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

test('with shuffle on, a row plays first and then the whole list in random order', async ({ page, errors }) => {
  await page.goto('/tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows).toHaveCount(200)
  await page.evaluate(async () => (await import('/src/player/engine.ts') as unknown as { setShuffle: (on: boolean) => void }).setShuffle(true))
  await rows.nth(2).getByRole('button', { name: `Play ${trackList()[2].title}` }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(501)
  const ids = (await queue(page)).ids
  const clicked = trackList()[2].id
  expect(ids[0]).toBe(clicked)
  expect(new Set(ids).size).toBe(501)
  // Past the first 50 too: their places in the list go up and down (in list order they would only go up).
  const place = new Map(trackList().map((t, i) => [t.id, i]))
  const later = ids.slice(51, 251).map((id) => place.get(id)!)
  expect(later.filter((p, i) => i > 0 && p < later[i - 1]).length).toBeGreaterThan(50)
  expect(errors).toEqual([])
})
