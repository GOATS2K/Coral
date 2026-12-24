import type { Page } from '@playwright/test'
import { albums, expect, real, reef, test } from './mock-api.ts'

// Task 471: Search goes on to the last match. "reef" has 450 tracks, albums and artists: three pages of each.
test.skip(real, 'needs the mocked 450 matches')

const content = (page: Page) => page.locator('.content')
const scrollTop = (page: Page) => content(page).evaluate((el) => el.scrollTop)
const toEnd = (page: Page) => content(page).evaluate((el) => { el.scrollTop = el.scrollHeight })
const searchPath = /^\/api\/search$/
const chip = (page: Page, name: string) => page.getByRole('group', { name: 'Show' }).getByRole('button', { name, exact: true })

/** The offsets of the search requests so far for one type. */
function offsets(page: Page, type: string) {
  const seen: number[] = []
  page.on('request', (r) => {
    const u = new URL(r.url())
    if (searchPath.test(u.pathname) && u.searchParams.get('type') === type) seen.push(Number(u.searchParams.get('offset') ?? 0))
  })
  return seen
}

async function queue(page: Page) {
  return page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const { store } = (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral
    return { ids: (store.get(atoms.queueAtom) as { track: { id: string } }[]).map((e) => e.track.id), index: store.get(atoms.indexAtom) as number }
  })
}

for (const { type, noun, rows, name } of [
  { type: 'Tracks', noun: 'tracks', rows: '.tracks .tr', name: 'Reef Track' },
  { type: 'Albums', noun: 'albums', rows: '.cards.wrap .card', name: 'Reef Album' },
  { type: 'Artists', noun: 'artists', rows: '.cards.wrap .card', name: 'Reef Artist' },
]) {
  test(`${type} goes on to the last match, 200 at a time`, { tag: '@firefox' }, async ({ page, errors }) => {
    const asked = offsets(page, type)
    await page.goto(`/search?q=reef&type=${type}`)
    const list = page.locator(rows)
    await expect(page.locator('.count')).toHaveText(`450 ${noun}`)
    await expect(list.first()).toContainText(`${name} 001`)
    expect(new Set(asked)).toEqual(new Set([0]))
    for (const n of [400, 450]) {
      await expect(async () => {
        await toEnd(page)
        await expect(list.last()).toContainText(`${name} ${n}`, { timeout: 500 })
      }).toPass()
    }
    // Only the rows near the screen are in the page.
    expect(await list.count()).toBeLessThan(400)
    expect([...new Set(asked)]).toEqual([0, 200, 400])
    expect(errors).toEqual([])
  })
}

test('See all opens its filter at the top', async ({ page, errors }) => {
  for (const type of ['Tracks', 'Albums', 'Artists']) {
    await page.goto('/search?q=reef')
    const section = page.locator('section').filter({ has: page.getByRole('heading', { name: type, exact: true }) }).last()
    await section.getByRole('button', { name: 'See all' }).click()
    await expect(chip(page, type)).toHaveAttribute('aria-pressed', 'true')
    await expect(page.locator('.count')).toHaveText(`450 ${type.toLowerCase()}`)
    expect(await scrollTop(page)).toBe(0)
  }
  expect(errors).toEqual([])
})

// "low tide" has 3 tracks and 1 album; every width holds one card.
test('See all is left out where the section shows every match', async ({ page }) => {
  await page.goto('/search?q=low tide')
  await expect(page.getByRole('heading', { name: 'Albums' })).toBeVisible()
  await expect(page.getByRole('button', { name: 'See all' })).toHaveCount(0)
})

test('new text and another filter start at the top', async ({ page }) => {
  await page.goto('/search?q=reef&type=Tracks')
  await expect(page.locator('.tracks .tr').first()).toBeVisible()
  await content(page).evaluate((el) => { el.scrollTop = 3000 })
  await page.getByRole('searchbox', { name: 'Search' }).filter({ visible: true }).fill('reef track')
  await expect.poll(() => scrollTop(page)).toBe(0)
  await content(page).evaluate((el) => { el.scrollTop = 3000 })
  await chip(page, 'All').evaluate((el: HTMLElement) => el.click())
  await expect.poll(() => scrollTop(page)).toBe(0)
})

test('an answer for old text never gets into the new list', async ({ page, server }) => {
  await page.goto('/search?q=reef&type=Albums')
  await expect(page.locator('.cards.wrap .card').first()).toBeVisible()
  const old = server.hold(searchPath, 'reef')
  await toEnd(page)
  await expect.poll(() => old.requests()).toBe(1)
  await page.getByRole('searchbox', { name: 'Search' }).filter({ visible: true }).fill('tide')
  await expect(page.locator('.count')).toHaveText('1 album')
  const answer = page.waitForResponse((r) => r.url().includes('query=reef'))
  old.release()
  await answer
  await expect(page.locator('.cards.wrap .card')).toHaveText([/Low Tide/])
  await expect(page.locator('.count')).toHaveText('1 album')
})

test('Back shows the same place at once, and loads only the old pages on screen', { tag: '@firefox' }, async ({ page, errors }) => {
  await page.goto('/search?q=reef&type=Artists')
  const cards = page.locator('.cards.wrap .card')
  await expect(cards.first()).toBeVisible()
  await expect(async () => {
    await toEnd(page)
    await expect(cards.last()).toContainText('Reef Artist 450', { timeout: 500 })
  }).toPass()
  await toEnd(page)
  const before = await scrollTop(page)
  await cards.last().click()
  await expect(page).toHaveURL(/\/artists\//)
  // Search has closed, so the change below loads nothing of it.
  await expect(page.locator('.count')).toHaveCount(0)
  // The library changes meanwhile: every page is old.
  await page.evaluate(async () => (await import('/src/api/queries.ts') as unknown as { libraryChanged: () => Promise<void> }).libraryChanged())
  const asked = offsets(page, 'Artists')
  await page.goBack()
  await expect.poll(() => scrollTop(page)).toBe(before)
  await expect(cards.last()).toContainText('Reef Artist 450')
  await expect.poll(() => [...asked]).toEqual([400])
  // The first page is old too, and loads when it shows.
  await content(page).evaluate((el) => { el.scrollTop = 0 })
  await expect.poll(() => asked.includes(0)).toBe(true)
  expect(new Set(asked).size).toBe(asked.length)
  expect(errors).toEqual([])
})

// Both open Search from Search, so the page changes with no other page between.
for (const way of ['the player’s title', 'Quick search'] as const) {
  test(`Back from ${way} to another filter shows the same place`, async ({ page, isMobile, errors }) => {
    test.skip(isMobile, 'the phone has neither')
    await page.goto('/search?q=reef&type=Tracks')
    await expect(page.locator('.tracks .tr').first()).toBeVisible()
    await content(page).evaluate((el) => { el.scrollTop = 150 * 52 })
    await page.getByRole('button', { name: 'Play Reef Track 151' }).click()
    await expect.poll(async () => (await queue(page)).ids.length).toBe(400)
    await expect.poll(() => scrollTop(page)).toBe(150 * 52)

    if (way === 'Quick search') {
      await page.keyboard.press('Control+k')
      const panel = page.getByRole('dialog', { name: 'Quick search' })
      await panel.getByRole('combobox').fill('reef')
      await panel.getByText('Show all results').click()
    } else {
      await page.getByRole('region', { name: 'Player' }).filter({ visible: true }).getByRole('link', { name: 'Reef Track 151' }).click()
    }
    await expect(page).toHaveURL(/\/search\?q=reef$/)
    await expect(page.getByRole('heading', { name: 'Top result' })).toBeVisible()
    await expect.poll(() => scrollTop(page)).toBe(0)
    await content(page).evaluate((el) => { el.scrollTop = 200 })
    await expect.poll(() => scrollTop(page)).toBe(200)

    await page.goBack()
    await expect(page.getByRole('button', { name: 'Play Reef Track 151' })).toBeInViewport()
    await expect.poll(() => scrollTop(page)).toBe(150 * 52)
    await page.goForward()
    await expect(page.getByRole('heading', { name: 'Top result' })).toBeVisible()
    await expect.poll(() => scrollTop(page)).toBe(200)
    // And again: the first Back didn't write over the place.
    await page.goBack()
    await expect.poll(() => scrollTop(page)).toBe(150 * 52)
    expect(errors).toEqual([])
  })
}

test('a track plays the matches from there, past the loaded ones, with 100 before it', async ({ page, errors }) => {
  await page.goto('/search?q=reef&type=Tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows.first()).toHaveAttribute('aria-setsize', '450')
  await content(page).evaluate((el) => { el.scrollTop = 150 * 52 })
  await page.getByRole('button', { name: 'Play Reef Track 151' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(400)
  expect(await queue(page)).toEqual({ ids: reef.slice(50).map((r) => r.track.id), index: 100 })
  expect(errors).toEqual([])
})

test('a double-click plays at once, and the rest joins the queue with no restart', async ({ page, server, errors }) => {
  await page.goto('/search?q=reef&type=Tracks')
  await expect(page.locator('.tracks .tr').first()).toBeVisible()
  await content(page).evaluate((el) => { el.scrollTop = 150 * 52 })
  const later = server.hold(searchPath)
  let streams = 0
  page.on('request', (r) => { if (r.url().includes(`/tracks/${reef[150].track.id}/`) || r.url().includes(`stream/${reef[150].track.id}`)) streams++ })
  await page.getByRole('listitem', { name: 'Reef Track 151' }).dblclick()
  // The server hasn't answered: the loaded matches play.
  await expect.poll(async () => (await queue(page)).ids.length).toBe(150)
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await expect(player.getByRole('button', { name: 'Pause' })).toBeVisible()
  const playing = () => page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const { store } = (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral
    return (store.get(atoms.queueAtom) as { key: string }[])[store.get(atoms.indexAtom) as number].key
  })
  const [key, before] = [await playing(), streams]
  later.release()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(400)
  expect(await queue(page)).toEqual({ ids: reef.slice(50).map((r) => r.track.id), index: 100 })
  expect(await playing()).toBe(key)
  expect(streams).toBe(before)
  expect(errors).toEqual([])
})

test('with shuffle on, the rest joins the tracks to come', async ({ page, server }) => {
  await page.goto('/search?q=reef&type=Tracks')
  await expect(page.locator('.tracks .tr').first()).toBeVisible()
  await page.evaluate(async () => (await import('/src/player/engine.ts') as unknown as { setShuffle: (on: boolean) => void }).setShuffle(true))
  const later = server.hold(searchPath)
  await page.getByRole('button', { name: 'Play Reef Track 003' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(200)
  later.release()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(450)
  const { ids, index } = await queue(page)
  expect(index).toBe(0)
  expect(ids[0]).toBe(reef[2].track.id)
  expect(new Set(ids).size).toBe(450)
  expect(ids.slice(200)).not.toEqual(reef.slice(200).map((r) => r.track.id))
})

test('a track under All plays on past the overview', async ({ page }) => {
  await page.goto('/search?q=reef')
  await page.getByRole('button', { name: 'Play Reef Track 002' }).click()
  await expect.poll(async () => (await queue(page)).ids.length).toBe(450)
  expect(await queue(page)).toEqual({ ids: reef.map((r) => r.track.id), index: 1 })
})

test('an album started while a match’s tracks load keeps its own queue', async ({ page, server }) => {
  await page.goto('/search?q=reef&type=Tracks')
  await expect(page.locator('.tracks .tr').first()).toBeVisible()
  const next = server.hold(searchPath)
  await page.getByRole('button', { name: 'Play Reef Track 001' }).click()
  await expect.poll(() => next.requests()).toBe(2)
  const album = albums[1].tracks ?? []
  await page.evaluate(async (t) => {
    (await import('/src/player/engine.ts') as unknown as { playTracks: (t: unknown[], i: number, c: unknown) => void }).playTracks(t, 0, { kind: 'album', id: 'album' })
  }, album)
  const answer = page.waitForResponse((r) => r.url().includes('offset=400'))
  next.release()
  await answer
  await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))))
  expect((await queue(page)).ids).toEqual(album.map((t) => t.id))
})

test('a page that fails keeps the list and offers Try again once', async ({ page, server }) => {
  await page.goto('/search?q=reef&type=Tracks')
  const rows = page.locator('.tracks .tr')
  await expect(rows.first()).toBeVisible()
  const asked = offsets(page, 'Tracks')
  server.fail(searchPath)
  await toEnd(page)
  const again = page.getByRole('button', { name: 'Try again' })
  await expect(again).toBeVisible()
  await toEnd(page)
  await expect(rows.last()).toHaveAttribute('aria-posinset', '200')
  expect(asked).toEqual([200])
  await again.click()
  await expect(rows.last()).not.toHaveAttribute('aria-posinset', '200')
  expect(asked.slice(0, 2)).toEqual([200, 200])
})
