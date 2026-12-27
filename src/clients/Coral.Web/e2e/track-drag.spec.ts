import type { Locator, Page } from '@playwright/test'
import { albums, expect, mixOf, mixTrack, playlistId, real, test, tune, tuneTracks } from './mock-api.ts'

// Tracks dragged onto a playlist in the sidebar, with the browser's own drag. Every drag is real mouse movement.
test.beforeEach(() => {
  test.skip(real, 'the fake library has Low Tide')
  test.skip(test.info().project.name === 'phone', 'dragging is for a mouse or pen')
})

const lowTide = albums[0]
const [low1, low2] = tuneTracks
const row = (page: Page, n: number) => page.locator('.content').getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
const night = (page: Page) => page.locator('.side-list').getByRole('link', { name: 'Night Drive' })
const status = (page: Page) => page.getByRole('status')
const chip = (page: Page) => page.locator('.drag-chip')
const mod = process.platform === 'darwin' ? 'Meta' : 'Control'

/** Presses on `from` and moves over `to`, and stays there. */
async function drag(page: Page, from: Locator, to: Locator) {
  const a = (await from.boundingBox())!
  const [x, y] = [a.x + a.width / 2, a.y + a.height / 2]
  await page.mouse.move(x, y)
  await page.mouse.down()
  await page.mouse.move(x + 6, y, { steps: 3 })
  await hover(page, to)
}
/** Chromium's test mouse enters with one move and is over it with the next. A real drag repeats it. */
async function hover(page: Page, to: Locator) {
  const b = (await to.boundingBox())!
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2, { steps: 5 })
  await page.mouse.move(b.x + b.width / 2 + 2, b.y + b.height / 2)
  await page.mouse.move(b.x + b.width / 2, b.y + b.height / 2)
}
async function dragTo(page: Page, from: Locator, to: Locator) {
  await drag(page, from, to)
  await expect(to).toHaveClass(/ drop/)
  await page.mouse.up()
}
/** The track ids of every add, in order. */
function adds(page: Page) {
  const sent: string[][] = []
  page.on('request', (r) => { if (r.method() === 'POST' && /\/api\/playlists\/[^/]+\/tracks$/.test(r.url())) sent.push((r.postDataJSON() as { trackIds: string[] }).trackIds) })
  return sent
}

test('a track goes to a playlist, with Undo', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await drag(page, row(page, 2), night(page))
  await expect(chip(page)).toHaveText('Low Tide 2')
  await expect(night(page)).toHaveClass(/ drop/)
  await expect(page.getByRole('link', { name: 'Favourites' })).toHaveClass(/no-drop/)
  await page.mouse.up()
  await expect(status(page)).toContainText('Added to Night Drive')
  expect(sent).toEqual([[lowTide.tracks[1].id]])
  await expect(chip(page)).toHaveCount(0)
  await expect(page.locator('.no-drop, .drop')).toHaveCount(0)
  await expect(page.locator('.tr.playing')).toHaveCount(0)

  const removed = page.waitForRequest((r) => r.method() === 'DELETE' && r.url().includes(playlistId))
  await status(page).getByRole('button', { name: 'Undo' }).click()
  await removed
})

test('picked rows all go, in list order, and another row goes alone', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 3).click({ modifiers: [mod] })
  await row(page, 1).click({ modifiers: [mod] })
  await drag(page, row(page, 3), night(page))
  await expect(chip(page)).toHaveText('2 tracks')
  await page.mouse.up()
  await expect.poll(() => sent).toEqual([[lowTide.tracks[0].id, lowTide.tracks[2].id]])
  await expect(page.locator('.tr.selected')).toHaveCount(2)
  await dragTo(page, row(page, 2), night(page))
  await expect.poll(() => sent[1]).toEqual([lowTide.tracks[1].id])
})

test('the player bar’s title and cover go too', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 1).dblclick()
  const player = page.getByRole('region', { name: 'Player' })
  await player.getByRole('button', { name: 'Pause' }).click()
  await dragTo(page, player.locator('.title'), night(page))
  await expect.poll(() => sent.length).toBe(1)
  await dragTo(page, player.locator('.art'), night(page))
  await expect.poll(() => sent).toEqual([[low1.id], [low1.id]])
  // The drag of a link opens nothing
  await expect(page).toHaveURL(new RegExp(lowTide.id))
})

test('Queue and Up next rows go, and still change places', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 1).dblclick()
  const player = page.getByRole('region', { name: 'Player' })
  await player.getByRole('button', { name: 'Pause' }).click()
  await player.getByRole('button', { name: 'Up next' }).click()
  const next = page.getByRole('complementary', { name: 'Up next' }).locator('.tr')
  await expect(next.first()).toHaveAccessibleName('Low Tide 2')
  await dragTo(page, next.first(), night(page))
  await expect.poll(() => sent).toEqual([[low2.id]])
  await expect(next.first()).toHaveAccessibleName('Low Tide 2')

  await page.getByRole('link', { name: 'See all' }).click()
  // The album page has the same rows: only the Queue's have a handle
  const queue = page.locator('.content .tr:has(.handle)')
  await expect(queue.nth(2)).toHaveAccessibleName('Low Tide 3')
  await dragTo(page, queue.nth(2), night(page))
  await expect.poll(() => sent[1]).toEqual([lowTide.tracks[2].id])
  await drag(page, queue.nth(2), queue.nth(1))
  const b = (await queue.nth(1).boundingBox())!
  await page.mouse.move(b.x + 200, b.y + 5, { steps: 3 })
  await page.mouse.up()
  await expect(queue.nth(1)).toHaveAccessibleName('Low Tide 3')
  expect(sent).toHaveLength(2)
})

test('letting go elsewhere or Escape changes nothing', async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await drag(page, row(page, 2), page.getByRole('heading', { level: 1 }))
  await page.mouse.up()
  await expect(chip(page)).toHaveCount(0)
  await drag(page, row(page, 2), night(page))
  await expect(night(page)).toHaveClass(/ drop/)
  await page.keyboard.press('Escape')
  await page.mouse.up()
  await expect(chip(page)).toHaveCount(0)
  await expect(status(page)).toHaveCount(0)
  expect(sent).toEqual([])
})

test('Favourites and Recently played say why when the track is let go there', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  for (const name of ['Favourites', 'Recently played']) {
    const fixed = page.locator('.side-list').getByRole('link', { name })
    // On the way to a playlist they say nothing
    await drag(page, row(page, 2), fixed)
    await expect(fixed).toHaveClass(/no-drop/)
    await expect(status(page)).toHaveCount(0)
    await page.mouse.up()
    await expect(status(page)).toHaveText('Tracks can only go to playlists.')
    await page.reload()
  }
  expect(sent).toEqual([])
})

test('offline no playlist takes a track, and the toast says why', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.goto(`/albums/${lowTide.id}`)
  await expect(night(page)).toBeVisible()
  await page.route('**/api/Auth/status', (r) => r.fulfill({ status: 502 }))
  await page.evaluate(async () => { ((await import('/src/state/net.ts')) as { setOffline: (off: boolean) => void }).setOffline(true) })
  await drag(page, row(page, 2), night(page))
  await expect(night(page)).toHaveClass(/no-drop/)
  await expect(status(page)).toHaveText('Can’t reach the server.')
  await page.mouse.up()
  await expect(chip(page)).toHaveCount(0)
  expect(sent).toEqual([])
})

test('a failed add shows the server’s message, or that it can’t be reached', async ({ page }) => {
  await page.goto(`/albums/${lowTide.id}`)
  let gone = true
  await page.route(/\/api\/playlists\/[^/]+\/tracks$/, (r) => gone ? r.fulfill({ status: 404, json: { error: 'Playlist or track not found.' } }) : r.abort())
  await dragTo(page, row(page, 2), night(page))
  await expect(status(page)).toHaveText('Playlist or track not found.')
  gone = false
  await dragTo(page, row(page, 2), night(page))
  await expect(status(page)).toHaveText('Couldn’t reach the server.')
})

test('the narrow sidebar opens its playlists over the Playlists icon', { tag: '@firefox' }, async ({ page }) => {
  const sent = adds(page)
  await page.setViewportSize({ width: 1000, height: 800 })
  await page.goto(`/albums/${lowTide.id}`)
  const list = page.locator('.rail-list')
  await drag(page, row(page, 2), page.locator('.rail').getByRole('link', { name: 'Playlists' }))
  await expect(list).toBeVisible()
  const to = list.getByRole('link', { name: 'Night Drive' })
  await hover(page, to)
  await expect(to).toHaveClass(/ drop/)
  await page.mouse.up()
  await expect(status(page)).toContainText('Added to Night Drive')
  await expect(list).toHaveCount(0)
  expect(sent).toHaveLength(1)
})

test('with many playlists the list scrolls near its edge, and the search field keeps its height', { tag: '@firefox' }, async ({ page }) => {
  await page.route((u) => u.pathname === '/api/playlists', (r) => r.fulfill({ json: Array.from({ length: 30 }, (_, i) => ({
    id: `00000000-0000-4000-8000-0000000ff0${10 + i}`, name: `List ${i + 1}`, description: '', trackCount: 0, durationInSeconds: 0, artworks: [],
    createdAt: '2026-12-10T12:00:00Z', updatedAt: '2026-12-10T12:00:00Z',
  })) }))
  await page.setViewportSize({ width: 1280, height: 700 })
  await page.goto(`/albums/${lowTide.id}`)
  const list = page.locator('.side-list')
  await expect(list.getByRole('link', { name: 'List 30' })).toBeAttached()
  expect((await page.locator('.sidebar .search-field').boundingBox())!.height).toBe(36)
  expect((await page.locator('.sidebar .brand').boundingBox())!.height).toBe(40)
  expect((await page.locator('.sidebar .account').boundingBox())!.height).toBe(44)
  await drag(page, row(page, 2), list)
  const b = (await list.boundingBox())!
  let n = 0
  await expect.poll(async () => {
    for (let i = 0; i < 5; i++) await page.mouse.move(b.x + 80 + (n++ % 2), b.y + b.height - 12)
    return list.evaluate((l) => l.scrollTop)
  }).toBeGreaterThan(200)
  await page.mouse.up()
})

test('a mix: known tunes go, the others don’t, and the time field takes the mouse', { tag: '@firefox' }, async ({ page, server }) => {
  const sent = adds(page)
  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { title: 'White label', artist: 'Somebody' }), tune(600)])
  await page.goto(`/mixes/${mixTrack.id}`)
  const rows = page.locator('.tl-page .tr')
  await dragTo(page, rows.nth(0).locator('.t'), night(page))
  await expect.poll(() => sent).toEqual([[low1.id]])
  for (const n of [1, 2]) {
    await drag(page, rows.nth(n).locator('.t'), night(page))
    await expect(chip(page)).toHaveCount(0)
    await page.mouse.up()
  }
  await rows.nth(0).locator('.tl-time').click()
  const field = page.getByRole('textbox', { name: 'Start time' })
  await field.press('End')
  const b = (await field.boundingBox())!
  await page.mouse.move(b.x + b.width - 3, b.y + b.height / 2)
  await page.mouse.down()
  await page.mouse.move(b.x + 6, b.y + b.height / 2, { steps: 6 })
  await expect(chip(page)).toHaveCount(0)
  await page.mouse.up()
  await expect(field).toBeFocused()
  expect(sent).toHaveLength(1)
})

test('the open playlist takes tracks between its rows, and at the end elsewhere on the page', { tag: '@firefox' }, async ({ page }) => {
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 2).dblclick()
  const player = page.getByRole('region', { name: 'Player' })
  await player.getByRole('button', { name: 'Pause' }).click()
  await night(page).click()
  const own = page.locator('.own-rows .tr')
  await expect(own).toHaveCount(1)
  const line = page.locator('.drop-line')

  // Above the first row's middle: before it
  await drag(page, player.locator('.title'), own.first())
  const b = (await own.first().boundingBox())!
  await page.mouse.move(b.x + 200, b.y + 8, { steps: 3 })
  await expect(line).toHaveAttribute('style', 'top: 0%;')
  await page.mouse.up()
  await expect(own).toHaveCount(2)
  await expect(own.first()).toHaveAccessibleName('Low Tide 2')
  await expect(line).toHaveCount(0)
  await expect(status(page)).toContainText('Added to Night Drive')
  await status(page).getByRole('button', { name: 'Undo' }).click()
  await expect(own).toHaveCount(1)
  await expect(own.first()).toHaveAccessibleName('Low Tide 1')

  // Over the title: at the end
  await drag(page, player.locator('.title'), page.locator('.hero h1'))
  await expect(line).toHaveAttribute('style', 'top: 100%;')
  await page.mouse.up()
  await expect(own.nth(1)).toHaveAccessibleName('Low Tide 2')

  // Its own rows aren't added again
  await drag(page, own.nth(1), own.first())
  await expect(line).toHaveCount(0)
  await page.mouse.up()
  await expect(own).toHaveCount(2)
})
