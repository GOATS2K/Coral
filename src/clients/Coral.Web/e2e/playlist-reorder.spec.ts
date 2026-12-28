import type { Page } from '@playwright/test'
import { albums, expect, playlistId, real, test } from './mock-api.ts'

// The user's playlist is reordered by dragging a row or with Alt+Up and Alt+Down, and the queue that plays it follows.
test.beforeEach(() => {
  test.skip(real, 'needs the mocked playlist')
  test.skip(test.info().project.name === 'phone', 'dragging is for a mouse or pen')
})

const rows = (page: Page) => page.locator('.own-rows .tr')
const order = (page: Page) => rows(page).evaluateAll((all) => all.map((r) => r.getAttribute('aria-label')!.replace('Low Tide ', '')).join(''))
const row = (page: Page, n: number) => page.locator('.own-rows').getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
const player = (page: Page) => page.getByRole('region', { name: 'Player' })
/** What the Up next panel shows after the playing track. */
const next = (page: Page) => page.getByRole('complementary', { name: 'Up next' }).getByRole('list').first().getByRole('listitem')
  .evaluateAll((all) => all.map((r) => r.getAttribute('aria-label')!.replace('Low Tide ', '')).join(''))
/** Plays the playlist, paused at its first track, with the Up next panel open. */
async function play(page: Page) {
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  await player(page).getByRole('button', { name: 'Pause' }).click()
  await player(page).getByRole('button', { name: 'Up next' }).click()
  await expect.poll(() => next(page)).toBe('23')
}

/** The playlist's page with Low Tide 1, 2 and 3, and the moves the server gets. */
async function open(page: Page) {
  const moves: number[] = []
  page.on('request', (r) => { if (r.method() === 'PUT' && r.url().endsWith('/position')) moves.push((r.postDataJSON() as { position: number }).position) })
  await page.goto('/')
  await page.evaluate(([id, ...trackIds]) => fetch(`/api/playlists/${id}/tracks`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ trackIds }),
  }), [playlistId, albums[0].tracks[1].id, albums[0].tracks[2].id])
  await page.goto(`/playlists/${playlistId}`)
  await expect(rows(page)).toHaveCount(3)
  return moves
}

/** Drags a row to `y` px from the top of another one, and stays there. */
async function drag(page: Page, from: number, to: number, y: number) {
  const a = (await row(page, from).boundingBox())!
  await page.mouse.move(a.x + 300, a.y + 26)
  await page.mouse.down()
  await page.mouse.move(a.x + 306, a.y + 26, { steps: 3 })
  const b = (await row(page, to).boundingBox())!
  await page.mouse.move(b.x + 300, b.y + y, { steps: 5 })
  await page.mouse.move(b.x + 302, b.y + y)
}

test('a dragged row moves, and the queue follows while the track plays on', { tag: '@firefox' }, async ({ page, errors }) => {
  const moves = await open(page)
  await play(page)
  const src = await page.evaluate(() => performance.getEntriesByType('resource').filter((r) => r.name.includes('/api/stream/tracks/')).length)

  await drag(page, 3, 2, 8)
  await expect(row(page, 3)).toHaveClass(/moving/)
  await expect(page.locator('.drop-line')).toHaveAttribute('style', /top: 33\.3/)
  await page.mouse.up()
  await expect.poll(() => order(page)).toBe('132')
  expect(await next(page)).toBe('32')
  await expect(page.locator('.drop-line, .moving')).toHaveCount(0)
  await expect.poll(() => moves).toEqual([1])

  // Down, to the end
  await drag(page, 1, 2, 44)
  await page.mouse.up()
  await expect.poll(() => order(page)).toBe('321')
  expect(await next(page)).toBe('')
  await expect.poll(() => moves).toEqual([1, 2])
  await expect(player(page).locator('.title')).toContainText('Low Tide 1')
  // The playing track's stream wasn't asked for again
  expect(await page.evaluate(() => performance.getEntriesByType('resource').filter((r) => r.name.includes('/api/stream/tracks/')).length)).toBe(src)

  expect(errors).toEqual([])
})

test('letting go in the row’s own place, above the list or with Escape moves nothing', { tag: '@firefox' }, async ({ page }) => {
  const moves = await open(page)
  await drag(page, 2, 2, 40)
  await page.mouse.up()
  await drag(page, 3, 1, 8)
  await expect(page.locator('.drop-line')).toHaveCount(1)
  const title = (await page.locator('.hero h1').boundingBox())!
  await page.mouse.move(title.x + 20, title.y + 10, { steps: 5 })
  await expect(page.locator('.drop-line')).toHaveCount(0)
  await page.mouse.up()
  await drag(page, 3, 1, 8)
  await page.keyboard.press('Escape')
  await page.mouse.up()
  await expect(page.locator('.moving')).toHaveCount(0)
  expect(await order(page)).toBe('123')
  expect(moves).toEqual([])
})

test('Alt+Up and Alt+Down move the focused row, which keeps the focus', { tag: '@firefox' }, async ({ page }) => {
  const moves = await open(page)
  await expect(row(page, 1)).toHaveAttribute('aria-description', /Move: Alt\+Up or Alt\+Down\.$/)
  await row(page, 1).focus()
  await page.keyboard.press('Alt+ArrowDown')
  await page.keyboard.press('Alt+ArrowDown')
  await page.keyboard.press('Alt+ArrowDown') // the last place already
  await expect.poll(() => order(page)).toBe('231')
  await expect(row(page, 1)).toBeFocused()
  await page.keyboard.press('Alt+ArrowUp')
  await expect.poll(() => order(page)).toBe('213')
  await expect(row(page, 1)).toBeFocused()
  await expect.poll(() => moves).toEqual([1, 2, 1])
  // Faster than the page draws: both presses move the same track
  await row(page, 2).evaluate((r) => {
    for (let i = 0; i < 2; i++) r.dispatchEvent(new KeyboardEvent('keydown', { key: 'ArrowDown', altKey: true, bubbles: true, cancelable: true }))
  })
  await expect.poll(() => order(page)).toBe('132')
  await expect.poll(() => moves).toEqual([1, 2, 1, 1, 2])
})

test('Play next stays next, and with shuffle on the order changes for shuffle off', async ({ page }) => {
  await open(page)
  await play(page)
  await row(page, 3).click({ button: 'right' })
  await page.getByRole('menuitem', { name: 'Play next' }).click()
  await expect.poll(() => next(page)).toBe('323')
  await row(page, 3).focus()
  await page.keyboard.press('Alt+ArrowUp')
  await expect.poll(() => next(page)).toBe('332')

  await player(page).getByRole('button', { name: 'Shuffle' }).click()
  const shuffled = await next(page)
  await row(page, 2).focus()
  await page.keyboard.press('Alt+ArrowUp')
  await expect.poll(() => order(page)).toBe('123')
  expect(await next(page)).toBe(shuffled)
  await player(page).getByRole('button', { name: 'Shuffle' }).click()
  await expect.poll(() => next(page)).toBe('323')
})

test('a move that isn’t saved goes back, in the queue too', async ({ page }) => {
  await open(page)
  await play(page)
  let answer = () => {}
  const held = new Promise<void>((done) => { answer = done })
  await page.route('**/position', async (r) => { await held; await r.fulfill({ status: 500, json: { error: 'No.' } }) })
  await row(page, 3).focus()
  await page.keyboard.press('Alt+ArrowUp')
  await page.keyboard.press('Alt+ArrowUp')
  await expect.poll(() => order(page)).toBe('312')
  expect(await next(page)).toBe('2')
  answer()
  await expect(page.getByRole('status')).toHaveText('Couldn’t move Low Tide 3')
  await expect.poll(() => order(page)).toBe('123')
  expect(await next(page)).toBe('23')
})
