import type { Page, Route } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// The tag editor (admins), against made-up tags for Low Tide's three tracks: open it from the album menu, change a
// tag, save into the files, Undo, and the not-saved dialog with Save in Coral.

test.beforeEach(() => test.skip(real, 'the fake library has the made-up tags'))

const lowTide = albums[0]
const ids = (lowTide.tracks ?? []).map((t) => t.id)

function tagsOf(id: string, i: number) {
  return {
    trackId: id, fileName: `0${i + 1} - Low Tide ${i + 1}.flac`, folder: 'Tidal Lines/Low Tide', format: 'FLAC', writable: true, notWritable: null,
    tags: [
      { key: 'title', value: `Low Tide ${i + 1}`, coralOnly: false, fileValue: null },
      { key: 'artist', value: 'Tidal Lines', coralOnly: false, fileValue: null },
      { key: 'album', value: 'Low Tide', coralOnly: false, fileValue: null },
      { key: 'date', value: '2021-05-14', coralOnly: false, fileValue: null },
      { key: 'genre', value: 'Ambient', coralOnly: false, fileValue: null },
      { key: 'label', value: 'Tide Records; Other Org', coralOnly: false, fileValue: null, count: 2 },
      { key: 'track', value: String(i + 1), coralOnly: false, fileValue: null },
    ],
    appData: [], stamp: `100:${i}`,
  }
}

/** The editor's routes; `save` answers PATCH /api/tracks/tags and records its bodies. */
async function editor(page: Page, save: (body: { tracks: { trackId: string; tags: Record<string, string | null> }[]; saveTo: string }) => unknown,
  progress?: () => unknown) {
  const saved: { tracks: { trackId: string; tags: Record<string, string | null> }[]; saveTo: string }[] = []
  let undone = 0
  const json = (route: Route, body: unknown) => route.fulfill({ json: body })
  await page.route((u) => u.pathname.startsWith('/api/tracks/') && /tags/.test(u.pathname), async (route) => {
    const req = route.request()
    const path = new URL(req.url()).pathname
    if (path === '/api/tracks/tags/read') return json(route, (req.postDataJSON() as { trackIds: string[] }).trackIds.map((id) => tagsOf(id, ids.indexOf(id))))
    if (path === '/api/tracks/tags/settings') return json(route, { saveTo: 'Files', recentNameTemplates: [] })
    if (path === '/api/tracks/tags/progress') return progress?.() ? json(route, progress()) : route.fulfill({ status: 204 })
    if (path === '/api/tracks/tags/credits/preview') return json(route, [])
    if (path === '/api/tracks/tags/undo') { undone++; return json(route, { results: [], saved: 0, canUndo: false }) }
    if (path === '/api/tracks/tags' && req.method() === 'PATCH') {
      const body = req.postDataJSON() as (typeof saved)[number]
      saved.push(body)
      return json(route, await save(body))
    }
    return route.fulfill({ status: 404, json: { error: 'Not mocked' } })
  })
  return { saved, undone: () => undone }
}

async function open(page: Page) {
  await page.goto(`/albums/${lowTide.id}`)
  await expect(async () => {
    const item = page.getByRole('menuitem', { name: 'Edit tags' })
    if (!await item.isVisible()) await page.getByRole('button', { name: 'More options', exact: true }).click()
    await item.click({ timeout: 1000 })
  }).toPass()
  await expect(page.getByRole('dialog')).toContainText('Edit tags')
}

const all = (body: { tracks: { trackId: string }[] }) => ({
  results: body.tracks.map((t) => ({ trackId: t.trackId, fileName: 'x.flac', outcome: 'Saved', reason: null, canSaveInCoral: false })),
  saved: body.tracks.length, canUndo: true,
})

test('a change saves into every file, and Undo takes it back', async ({ page }) => {
  const server = await editor(page, all)
  await open(page)
  const save = page.getByRole('button', { name: 'Save', exact: true })
  await expect(save).toBeDisabled()

  const genre = page.getByRole('textbox', { name: 'Genre', exact: true })
  await genre.fill('Ambient')
  await expect(save).toBeDisabled()
  await genre.fill('Dub')
  await expect(save).toBeEnabled()
  await save.click()

  await expect(page.getByText('Saved 3 files.')).toBeVisible()
  expect(server.saved).toHaveLength(1)
  expect(server.saved[0].saveTo).toBe('Files')
  expect(server.saved[0].tracks.map((t) => t.tags)).toEqual([{ genre: 'Dub' }, { genre: 'Dub' }, { genre: 'Dub' }])

  await page.getByRole('button', { name: 'Undo' }).click()
  await expect.poll(() => server.undone()).toBe(1)
})

test('an Undo that fails says why', async ({ page }) => {
  await editor(page, all)
  await page.route('**/api/tracks/tags/undo', (route) => route.fulfill({ status: 409, json: { error: 'The last change is not done yet. Coral tries again.' } }))
  await open(page)
  await page.getByRole('textbox', { name: 'Genre', exact: true }).fill('Dub')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await page.getByRole('button', { name: 'Undo' }).click()
  await expect(page.getByText('The last change is not done yet. Coral tries again.')).toBeVisible()
})

test('a file that cannot be saved offers Save in Coral', async ({ page }) => {
  const server = await editor(page, (body) => body.saveTo === 'Coral' ? all(body) : {
    results: body.tracks.map((t, i) => ({ trackId: t.trackId, fileName: `0${i + 1}.flac`, outcome: i === 0 ? 'NotSaved' : 'Saved', reason: i === 0 ? 'This file is read-only.' : null, canSaveInCoral: i === 0 })),
    saved: body.tracks.length - 1, canUndo: true,
  })
  await open(page)
  await page.getByRole('textbox', { name: 'Album', exact: true }).fill('Low Tide (Deluxe)')
  await page.getByRole('button', { name: 'Save', exact: true }).click()

  const dialog = page.getByRole('dialog')
  await expect(dialog).toContainText('1 file not saved')
  await expect(dialog).toContainText('2 files saved.')
  await expect(dialog).toContainText('This file is read-only.')
  await dialog.getByRole('button', { name: 'Save in Coral' }).click()
  await expect.poll(() => server.saved.length).toBe(2)
  // Save in Coral once leaves "Save to" as it was (remember: false)
  expect(server.saved[1]).toEqual({ saveTo: 'Coral', remember: false, tracks: [{ trackId: ids[0], tags: { album: 'Low Tide (Deluxe)' }, stamp: '100:0' }] })
  expect(server.saved[0]).toMatchObject({ saveTo: 'Files', remember: true })
})

test('the year shows and keeps the whole date', async ({ page }) => {
  await editor(page, all)
  await open(page)
  await expect(page.getByRole('textbox', { name: 'Year', exact: true })).toHaveValue('2021-05-14')
})

test('a field the files store twice says so', async ({ page }) => {
  await editor(page, all)
  await open(page)
  await expect(page.getByText('Label · 2 values')).toBeVisible()
})

test('fill from filename puts the values in the fields, and Save saves them with the typed ones', async ({ page }) => {
  const server = await editor(page, all)
  await open(page)
  await page.getByRole('textbox', { name: 'Genre', exact: true }).fill('Dub')
  await page.getByRole('button', { name: 'Fill from filename' }).click()
  await page.getByRole('textbox', { name: 'Template' }).fill('{title}')
  await page.getByRole('radio', { name: 'UPPER' }).click()
  const titles = page.getByRole('textbox', { name: /^Title, / })
  const filled = await titles.evaluateAll((all) => all.map((e) => (e as HTMLInputElement).value))
  expect(filled).toEqual(filled.map((t) => t.toUpperCase()))
  await titles.first().fill('Typed after')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect.poll(() => server.saved.length).toBe(1)
  expect(server.saved[0].tracks.map((t) => t.tags)).toEqual(filled.map((title, i) => ({ genre: 'Dub', title: i ? title : 'Typed after' })))
})

test('Ctrl+Down and Ctrl+Up move between tracks in the same column', async ({ page }) => {
  await editor(page, all)
  await open(page)
  const artists = page.getByRole('textbox', { name: /^Artist, / })
  await artists.first().focus()
  await page.keyboard.press('Control+ArrowUp')
  await expect(artists.first()).toBeFocused()
  await page.keyboard.press('Control+ArrowDown')
  await page.keyboard.type('Typed over')
  await expect(artists.nth(1)).toHaveValue('Typed over')
  await page.keyboard.press('Control+ArrowDown')
  await page.keyboard.press('Control+ArrowDown')
  await expect(artists.nth(2)).toBeFocused()
  await page.keyboard.press('Control+ArrowUp')
  await expect(artists.nth(1)).toBeFocused()
})

test('typed values stay when filling is undone, and closing with changes asks first', async ({ page }) => {
  await editor(page, all)
  await open(page)
  const genre = page.getByRole('textbox', { name: 'Genre', exact: true })
  await genre.fill('Dub')
  await page.getByRole('button', { name: 'Fill from filename' }).click()
  // Esc closes the templates menu first, and the editor stays
  await page.getByRole('button', { name: 'Templates' }).click()
  await expect(page.getByRole('menu', { name: 'Templates' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('menu', { name: 'Templates' })).toBeHidden()
  await expect(page.getByRole('dialog', { name: 'Low Tide' })).toBeVisible()
  await page.getByRole('button', { name: 'Undo fill' }).click()
  await expect(genre).toHaveValue('Dub')

  // Then Esc asks; Keep editing goes back to the field with the value
  await genre.focus()
  await page.keyboard.press('Escape')
  const ask = page.getByRole('dialog', { name: 'Discard your changes?' })
  await expect(ask).toBeVisible()
  await ask.getByRole('button', { name: 'Keep editing' }).click()
  await expect(ask).toBeHidden()
  await expect(genre).toHaveValue('Dub')
  await expect(genre).toBeFocused()

  // Cancel asks too, and Discard closes the editor
  await page.getByRole('button', { name: 'Cancel' }).click()
  await page.getByRole('dialog', { name: 'Discard your changes?' }).getByRole('button', { name: 'Discard' }).click()
  await expect(page.getByRole('dialog')).toHaveCount(0)
})

test('closing without changes asks nothing', async ({ page }) => {
  await editor(page, all)
  await open(page)
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
})

test('after an album change the app goes to the new album', async ({ page }) => {
  const to = albums[1].id
  await editor(page, (body) => ({ ...all(body), albumMoves: [{ from: lowTide.id, to }] }))
  await open(page)
  await page.getByRole('textbox', { name: 'Album', exact: true }).fill('Low Tide (Deluxe)')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page).toHaveURL(new RegExp(`/albums/${to}$`))
})

test('a long save says how far it is, and goes on when the editor closes', async ({ page }) => {
  let finish = () => {}
  const done = new Promise<void>((r) => { finish = r })
  await editor(page, async (body) => { await done; return all(body) }, () => ({ kind: 'Tags', done: 1, total: 3 }))
  await open(page)
  await page.getByRole('textbox', { name: 'Genre', exact: true }).fill('Dub')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect(page.getByRole('dialog').getByText('Saving · 1 of 3')).toBeVisible()

  // Esc closes the editor without a question; the save goes on in a notice
  await page.keyboard.press('Escape')
  await expect(page.getByRole('dialog')).toHaveCount(0)
  await expect(page.getByRole('status').getByText('Saving · 1 of 3')).toBeVisible()
  finish()
  await expect(page.getByText('Saved 3 files.')).toBeVisible()
})
