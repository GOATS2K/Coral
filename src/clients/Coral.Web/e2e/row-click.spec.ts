import type { Locator, Page } from '@playwright/test'
import { albums, expect, mixOf, mixTrack, playlistId, real, test, tune, tuneTracks } from './mock-api.ts'

// One click or tap anywhere on a track row plays it, in every list. What must not play is read right after the click:
// a play changes the queue while the click runs.

test.skip(real, 'needs the fake library')

const lowTide = albums[0]
const press = (l: Locator) => test.info().project.name === 'phone' ? l.tap() : l.click()
const title = (row: Locator) => row.locator('.t b')
const albumRow = (page: Page, n: number) => page.locator('.tracks .tr').filter({ hasText: `Low Tide ${n}` })
/** The queue's entries. Each play makes new ones. */
const queue = (page: Page) => page.evaluate(async () => {
  const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
  const { store } = (window as unknown as { __coral: { store: { get: (a: unknown) => unknown } } }).__coral
  return { keys: (store.get(atoms.queueAtom) as { key: string }[]).map((i) => i.key), index: store.get(atoms.indexAtom) }
})

test('one click on a title plays, in the lists of a page', { tag: '@firefox' }, async ({ page }) => {
  for (const url of [`/albums/${lowTide.id}`, `/playlists/${playlistId}`, '/tracks', '/search?q=reef&type=Tracks']) {
    await page.goto(url)
    const row = page.locator('.tracks .tr').first()
    await press(title(row))
    await expect(row, url).toHaveClass(/playing/)
  }
})

test('one click plays in Up next and the Queue, and the Queue’s handle plays nothing', { tag: '@firefox' }, async ({ page, isMobile }) => {
  await page.goto(`/albums/${lowTide.id}`)
  await press(title(albumRow(page, 1)))
  if (!isMobile) {
    await page.getByRole('region', { name: 'Player' }).getByRole('button', { name: 'Up next' }).click()
    const next = page.getByRole('complementary', { name: 'Up next' }).locator('.tr')
    await expect(next.first()).toHaveAccessibleName('Low Tide 2')
    // The list moves up under the pointer: the second click of a double-click plays nothing more
    await title(next.first()).dblclick()
    expect((await queue(page)).index).toBe(1)
    await expect(albumRow(page, 2)).toHaveClass(/playing/)
    await page.getByRole('link', { name: 'See all' }).click()
  } else {
    await page.evaluate(() => { history.pushState(null, '', '/queue'); dispatchEvent(new PopStateEvent('popstate')) })
  }
  const rows = page.locator('.content .tr:has(.handle)')
  const before = await queue(page)
  await press(rows.nth(2).locator('.handle'))
  expect(await queue(page)).toEqual(before)
  await press(title(rows.nth(2)))
  await expect(rows.nth(2)).toHaveClass(/playing/)
})

test('a double-click starts the track once', { tag: '@firefox' }, async ({ page }) => {
  await page.goto(`/albums/${lowTide.id}`)
  await expect(albumRow(page, 2)).toBeVisible()
  await page.evaluate(async () => {
    const atoms = await import('/src/state/atoms.ts') as unknown as Record<string, unknown>
    const w = window as unknown as { plays: number; __coral: { store: { sub: (a: unknown, f: () => void) => void } } }
    w.plays = 0
    w.__coral.store.sub(atoms.queueAtom, () => { w.plays++ })
  })
  await title(albumRow(page, 2)).dblclick()
  await expect(albumRow(page, 2)).toHaveClass(/playing/)
  expect(await page.evaluate(() => (window as unknown as { plays: number }).plays)).toBe(1)
})

test('editing a start time plays nothing', { tag: '@firefox' }, async ({ page, server }) => {
  const [low1, low2, low3] = tuneTracks
  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { track: low2 }), tune(600, { track: low3 })])
  await page.goto(`/mixes/${mixTrack.id}`)
  const rows = page.locator('.tl-page .tr')
  const field = page.getByRole('textbox', { name: 'Start time' })
  const nothing = async () => expect((await queue(page)).keys).toEqual([])

  await press(rows.nth(1).locator('.tl-time'))
  await expect(field).toBeFocused()
  await nothing()

  // Text selected with the mouse, let go outside the field
  const from = (await field.boundingBox())!
  const to = (await title(rows.nth(1)).boundingBox())!
  await page.mouse.move(from.x + from.width - 6, from.y + from.height / 2)
  await page.mouse.down()
  await page.mouse.move(to.x + 10, from.y + from.height / 2, { steps: 4 })
  await page.mouse.up()
  await expect(field).toBeFocused()
  await nothing()

  // A click on another row saves the time. A new click plays.
  await field.fill('04:15')
  await press(title(rows.nth(2)))
  await nothing()
  await expect(page.getByText('Moved to 04:15')).toBeVisible()
  // Another row: a second tap on the same one would be a double-tap
  await press(title(rows.nth(0)))
  expect((await queue(page)).keys).toHaveLength(1)
})

test('a tap that closes a menu plays nothing', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'touch only')
  await page.goto(`/albums/${lowTide.id}`)
  const menu = page.getByRole('menu')
  // On a phone the scroll to the row can close the menu at once, so again
  await expect(async () => {
    await albumRow(page, 1).getByRole('button', { name: /^More options/ }).click()
    await expect(menu).toBeVisible({ timeout: 1000 })
  }).toPass()
  const number = (await albumRow(page, 3).locator('.n').boundingBox())!
  await page.touchscreen.tap(number.x + 4, number.y + number.height / 2)
  await expect(menu).toHaveCount(0)
  expect((await queue(page)).keys).toEqual([])
  await title(albumRow(page, 3)).tap()
  await expect(albumRow(page, 3)).toHaveClass(/playing/)
})
