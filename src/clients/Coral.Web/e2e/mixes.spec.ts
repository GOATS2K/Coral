import type { Page } from '@playwright/test'
import { expect, mixOf, mixTrack, real, test, tune, tuneTracks } from './mock-api.ts'

// A mix's tracklist: the offer, the page, edits with Undo, the import, and the player going from tune to tune.
test.skip(real, 'needs the fake mix')

const [low1, low2, low3, salt1, salt2] = tuneTracks
const page1 = `/mixes/${mixTrack.id}`
const rows = (page: Page) => page.locator('.tl-page .tr')
const lines = async (page: Page) => (await rows(page).locator('.t b').allInnerTexts()).join('; ')
const player = (page: Page, wide: boolean) => page.locator(wide ? '.player .now' : '.mini .t')

/** Opens a row's menu and picks an item. On a phone the scroll to the row can close the menu at once, so again. */
async function pick(page: Page, row: number, item: string) {
  await expect(async () => {
    await rows(page).nth(row).focus()
    await page.keyboard.press('Shift+F10')
    await page.getByRole('menuitem', { name: item }).click({ timeout: 1000 })
  }).toPass()
}
const undo = (page: Page) => page.getByRole('status').getByRole('button', { name: 'Undo' }).click()

test('the offer makes a tracklist, and × hides it with Undo', async ({ page, server }) => {
  await page.goto(`/albums/${mixTrack.album.id}`)
  await expect(page.getByText('This looks like a mix.')).toBeVisible()
  await page.getByRole('button', { name: 'Hide this' }).click()
  await expect(page.getByText('This looks like a mix.')).toBeHidden()
  await undo(page)

  await page.getByRole('button', { name: 'Make a tracklist' }).click()
  await expect(page).toHaveURL(page1)
  await expect(page.getByText('Finding the tracks in this mix. This can take a few minutes.')).toBeVisible()

  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { matches: [low2, low3, salt1, salt2] }), tune(600, { track: low3, maybe: true, matches: [low3] })])
  await page.reload()
  // A "Maybe" is counted on its own, and an ID - ID keeps the tracks it can be
  await expect(page.getByText('Mix · 31:00 · 1 of 3 tracks known · 1 maybe')).toBeVisible()
  expect(await lines(page)).toBe('Low Tide 1; ID - ID; Low Tide 3')
  await expect(rows(page).nth(1).locator('.tl-maybe')).toHaveCount(0)
  await pick(page, 1, 'Choose track')
  await page.getByRole('dialog', { name: 'Choose track' }).getByRole('listitem', { name: 'Salt Marsh 1' }).click()
  await expect(page.getByText('2 of 3 tracks known · 1 maybe')).toBeVisible()
})

test('while Coral learns the library the page counts, and the lines stay in every state', async ({ page, server }) => {
  await page.clock.install()
  server.mix = mixOf([tune(0, { track: low1 })], { state: 'Learning', learning: { done: 12400, total: 28000 } })
  await page.goto(page1)
  await expect(page.getByText('Coral is still learning your library: 12,400 of 28,000 tracks.')).toBeVisible()
  await expect(rows(page)).toHaveCount(1)
  server.mix = { ...server.mix, learning: { done: 12500, total: 28000, secondsLeft: 9900 } }
  await page.clock.runFor(6000)
  await expect(page.getByText('12,500 of 28,000 tracks. About 2 h 45 min left.')).toBeVisible()

  server.mix = { ...server.mix, state: 'Failed', learning: undefined }
  await page.clock.runFor(6000)
  await expect(page.getByText('Coral can’t read this file.')).toBeVisible()
  await expect(rows(page)).toHaveCount(1)
  await page.getByRole('button', { name: 'Try again' }).click()
  await expect(page.getByText('Finding the tracks in this mix.')).toBeVisible()
  await expect(rows(page)).toHaveCount(1)
})

test('a fault of Coral’s own never blames the file', async ({ page, server }) => {
  server.mix = mixOf([], { state: 'SearchFailed' })
  await page.goto(page1)
  await expect(page.getByText('Couldn’t look for the tracks. Try again.')).toBeVisible()
  await page.getByRole('button', { name: 'Try again' }).click()
  await expect(page.getByText('Finding the tracks in this mix.')).toBeVisible()
})

test('a server that can’t search says so', async ({ page, server }) => {
  server.mix = mixOf([], { state: 'Learning', problem: 'Coral can’t look for tracks right now. Check the server log.' })
  await page.goto(page1)
  await expect(page.getByText('Coral can’t look for tracks right now. Check the server log.')).toBeVisible()
  await expect(page.getByRole('progressbar')).toHaveCount(0)
})

test('Maybe opens the list of matches: pick one, Undo, and replace it later', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { track: low2, maybe: true, matches: [low2, salt1, salt2] }), tune(600, { track: low3, maybe: true, matches: [low3] })])
  await page.goto(page1)
  await expect(rows(page).nth(2).locator('.tl-maybe')).toHaveText('Maybe')
  const pill = rows(page).nth(1).locator('.tl-maybe')
  await expect(pill).toHaveText('Maybe · 3 matches')

  await pill.click()
  const dialog = page.getByRole('dialog', { name: 'Choose track' })
  await dialog.getByRole('listitem', { name: 'Salt Marsh 1' }).click()
  await expect(rows(page).nth(1).locator('.t b')).toHaveText('Salt Marsh 1')
  await expect(pill).toHaveCount(0)
  await undo(page)
  await expect(pill).toHaveText('Maybe · 3 matches')
  expect(server.saves[1]).toMatchObject({ undo: true, edited: false })

  await pick(page, 1, 'This is right')
  await expect(pill).toHaveCount(0)
  await pick(page, 1, 'Choose track')
  await expect(dialog.getByRole('listitem', { name: 'Low Tide 2' }).getByRole('img', { name: 'Chosen' })).toBeVisible()
  await dialog.getByRole('listitem', { name: 'Salt Marsh 2' }).click()
  await expect(rows(page).nth(1).locator('.t b')).toHaveText('Salt Marsh 2')
})

test('every line can be changed: name, time, add, ID - ID, remove', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(300), tune(300, { title: 'Paper Engine', artist: 'Kite Theory', over: true }), tune(600, { track: low3 })])
  await page.goto(page1)
  await pick(page, 1, 'Name this track')
  const dialog = page.getByRole('dialog', { name: 'Name this track' })
  await dialog.getByLabel('Track').fill('Mira Holt - Two Rivers')
  await dialog.getByRole('button', { name: 'Use this name' }).click()
  await expect(rows(page).nth(1)).toContainText('Two RiversMira Holt')

  await rows(page).nth(1).getByRole('button', { name: 'Start time 05:00' }).click()
  await page.getByRole('textbox', { name: 'Start time' }).fill('04:15')
  await page.keyboard.press('Enter')
  await expect(page.getByText('Moved to 04:15')).toBeVisible()
  // The tune played over it moves along
  expect(server.mix?.tunes.map((t) => t.start)).toEqual([0, 255, 255, 600])

  await pick(page, 0, 'Add a track after this')
  await expect(page.getByText('Added')).toBeVisible()
  await expect.poll(() => lines(page)).toBe('Low Tide 1; ID - ID; Two Rivers; Paper Engine; Low Tide 3')
  await pick(page, 4, 'Change to ID - ID')
  await expect.poll(() => lines(page)).toBe('Low Tide 1; ID - ID; Two Rivers; Paper Engine; ID - ID')
  await pick(page, 1, 'Remove')
  await expect.poll(() => lines(page)).toBe('Low Tide 1; Two Rivers; Paper Engine; ID - ID')
})

test('a save that fails puts the line back', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { track: low2 })])
  await page.goto(page1)
  await expect(rows(page)).toHaveCount(2)
  server.mix = { ...server.mix, revision: 7 }
  await pick(page, 1, 'Remove')
  await expect(page.getByText('The tracklist changed. Try again.')).toBeVisible()
  await expect(rows(page)).toHaveCount(2)
  await pick(page, 1, 'Remove')
  await expect(rows(page)).toHaveCount(1)
})

test('Undo changes nothing when the list changed since', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(300, { track: low2 }), tune(600, { track: low3 })])
  await page.goto(page1)
  await pick(page, 0, 'Remove')
  await expect(rows(page)).toHaveCount(2)
  // Another window removes a line too, and this one hears of it
  server.mix = { ...server.mix, revision: server.mix.revision + 1, tunes: server.mix.tunes.slice(1) }
  await page.evaluate(async (id) => {
    const { mixesChanged } = (await import('/src/api/queries.ts')) as { mixesChanged: (id: string) => Promise<void> }
    await mixesChanged(id)
  }, mixTrack.id)
  await expect(rows(page)).toHaveCount(1)
  await undo(page)
  await expect(page.getByText('Couldn’t undo. The tracklist changed.')).toBeVisible()
  expect(await lines(page)).toBe('Low Tide 3')
})

test('an import without times says why it can’t', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 })])
  await page.goto(page1)
  await page.getByRole('button', { name: 'Import' }).click()
  const dialog = page.getByRole('dialog', { name: 'Import a tracklist' })
  await dialog.getByLabel('Tracklist').fill('Salt Marsh 1\nUntitled Dub\nID')
  await expect(dialog.getByText('Without a time: 3')).toBeVisible()
  await expect(dialog.getByRole('button', { name: 'Import' })).toBeDisabled()
  await dialog.getByLabel('Tracklist').fill('0:00 Salt Marsh 1')
  await expect(dialog.getByText('1 track, 1 in your library')).toBeVisible()
})

test('an import that meets a change keeps its text, and then works', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 })])
  await page.goto(page1)
  await page.getByRole('button', { name: 'Import' }).click()
  const dialog = page.getByRole('dialog', { name: 'Import a tracklist' })
  await dialog.getByLabel('Tracklist').fill('0:00 Salt Marsh 1\n5:00 Untitled Dub')
  await expect(dialog.getByText('2 tracks, 1 in your library')).toBeVisible()
  server.mix = { ...server.mix, revision: 7 }
  await dialog.getByRole('button', { name: 'Import' }).click()
  await expect(dialog.getByText('The tracklist changed. Try again.')).toBeVisible()
  await expect(dialog.getByLabel('Tracklist')).toHaveValue('0:00 Salt Marsh 1\n5:00 Untitled Dub')
  await dialog.getByRole('button', { name: 'Import' }).click()
  await expect(dialog).toBeHidden()
  await expect.poll(() => lines(page)).toBe('Salt Marsh 1; Untitled Dub')
})

test('export shows the text, and removing the tracklist can be undone', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(300)])
  await page.goto(page1)
  await page.getByRole('button', { name: 'Export' }).click()
  await expect(page.getByLabel('Tracklist as text')).toHaveValue('00:00 Tidal Lines - Low Tide 1\n05:00 ID - ID')
  await page.getByRole('dialog').getByRole('button', { name: 'Back' }).click()

  await page.locator('.hero').getByRole('button', { name: 'More options' }).click()
  await page.getByRole('menuitem', { name: 'Remove tracklist' }).click()
  await expect(page).toHaveURL(`/albums/${mixTrack.album.id}`)
  await undo(page)
  await expect.poll(() => server.mix?.tunes.length).toBe(2)
})

test('the player shows the tune of the moment, and Next and Previous go from tune to tune', async ({ page, server }, info) => {
  const wide = info.project.name === 'desktop'
  // The stream is 4 s long, so the tunes are a second apart
  server.mix = mixOf([tune(0, { track: low1 }), tune(1, { track: salt1, maybe: true }), tune(1, { title: 'Paper Engine', over: true }), tune(2)])
  await page.goto(page1)
  const now = player(page, wide)
  // Paused, so the time stands still
  await page.evaluate(async (tracks) => {
    const engine = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    const { audio } = (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral
    engine.playTracks(tracks)
    await new Promise<void>((done) => {
      const check = () => (audio.currentTime > 0.05 ? done() : requestAnimationFrame(check))
      check()
    })
    engine.pause()
  }, [mixTrack, low3])
  await expect(now).toContainText('Low Tide 1')
  await expect(now).toContainText('Night Ferry Mix')
  await expect(rows(page).nth(0)).toHaveClass(/playing/)

  const next = page.getByRole('button', { name: 'Next track' })
  await next.click()
  await expect(now).toContainText('Salt Marsh 1')
  await expect(now.locator('.tl-maybe')).toHaveText('Maybe')
  await next.click()
  await expect(now).toContainText('ID - ID')
  await expect(now.locator('.tl-maybe')).toHaveCount(0)
  if (wide) {
    // In a tune's first 3 seconds Previous goes to the one before
    await page.getByRole('button', { name: 'Previous track' }).click()
    await expect(now).toContainText('Salt Marsh 1')
    await next.click()
    await expect(now).toContainText('ID - ID')
    await expect(page.locator('.player .slider .mark')).toHaveCount(2)
    await page.getByRole('button', { name: 'Up next' }).click()
    await expect(page.getByRole('complementary', { name: 'Tracklist' }).locator('.playing')).toContainText('ID - ID')
    // The tracklist has Up next's edge, and its width
    const width = async () => (await page.getByRole('complementary', { name: 'Tracklist' }).boundingBox())!.width
    const from = await width()
    await page.getByRole('separator', { name: 'Width of Up next' }).press('ArrowLeft')
    await expect.poll(width).toBeGreaterThan(from)
  }
  // Past the last tune the queue moves on
  await next.click()
  await expect(now).toContainText('Low Tide 3')
  await expect(now).not.toContainText('Night Ferry Mix')
  if (wide) await expect(page.getByRole('complementary', { name: 'Up next' })).toBeVisible()
})

test('a mix that can’t play is skipped, past its tunes', async ({ page, server }, info) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(2, { track: low2 })])
  server.fail(new RegExp(`/api/stream/tracks/${mixTrack.id}$`), 404, 99)
  await page.goto(page1)
  await expect(rows(page)).toHaveCount(2)
  await page.evaluate(async (tracks) => {
    const engine = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    engine.playTracks(tracks)
  }, [mixTrack, low3])
  const now = player(page, info.project.name === 'desktop')
  await expect(now).toContainText('Can’t play this track · skipping')
  await expect(now).toContainText('Low Tide 3')
  await expect(now).not.toContainText('Can’t play')
})

test('a seek right after Play starts the track there, as Play on sends them', async ({ page, server }) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(2, { track: low2 })])
  await page.goto(page1)
  await page.evaluate(async (track) => {
    const engine = (await import('/src/player/engine.ts')) as unknown as Record<string, (...x: unknown[]) => unknown>
    engine.playTracks([track])
    engine.seek(2.5)
  }, mixTrack)
  await expect.poll(() => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.currentTime)).toBeGreaterThan(2.4)
})

test('a click on a tune plays the mix from there', async ({ page, server }, info) => {
  server.mix = mixOf([tune(0, { track: low1 }), tune(2, { track: low2 })])
  await page.goto(page1)
  await pick(page, 1, 'Play the mix from here')
  await expect(player(page, info.project.name === 'desktop')).toContainText('Low Tide 2')
})
