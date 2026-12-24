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
    appData: [], hasCover: true, stamp: `100:${i}`,
  }
}

/** The editor's routes; `save` answers PATCH /api/tracks/tags and records its bodies. */
async function editor(page: Page, save: (body: { tracks: { trackId: string; tags: Record<string, string | null> }[]; saveTo: string }) => unknown,
  progress?: () => unknown) {
  const saved: { tracks: { trackId: string; tags: Record<string, string | null> }[]; saveTo: string }[] = []
  let undone = 0
  let renamed = 0
  const json = (route: Route, body: unknown) => route.fulfill({ json: body })
  await page.route((u) => u.pathname.startsWith('/api/tracks/') && /tags|cover|rename/.test(u.pathname), async (route) => {
    const req = route.request()
    const path = new URL(req.url()).pathname
    if (path === '/api/tracks/tags/read') return json(route, (req.postDataJSON() as { trackIds: string[] }).trackIds.map((id) => tagsOf(id, ids.indexOf(id))))
    if (path === '/api/tracks/tags/settings') return json(route, { saveTo: 'Files', recentRenameTemplates: [], recentNameTemplates: [] })
    if (path === '/api/tracks/tags/progress') return progress?.() ? json(route, progress()) : route.fulfill({ status: 204 })
    if (path === '/api/tracks/cover/targets') return json(route, { folderOffered: true })
    if (path === '/api/tracks/tags/credits/preview') return json(route, [])
    if (path === '/api/tracks/rename/preview') {
      const { trackIds, template } = req.postDataJSON() as { trackIds: string[]; template: string }
      // The server sees a file already in the folder: this template clashes with it
      const clash = template === '{album}'
      return json(route, {
        files: trackIds.map((id, i) => ({ trackId: id, now: `0${i + 1} - Low Tide ${i + 1}.flac`, name: `Server ${i + 1}.flac`, folder: '', blocked: false, needs: [], moves: false, changes: true })),
        error: clash ? 'Some files would get the same name.' : template === 'nul' ? 'Windows cannot use nul as a name.' : null, count: clash || template === 'nul' ? 0 : trackIds.length, coverMoves: false, cueFiles: true,
      })
    }
    if (path === '/api/tracks/tags/from-names/preview') {
      const { trackIds } = req.postDataJSON() as { trackIds: string[] }
      return json(route, { names: ['TITLE'], misses: 0, files: trackIds.map((id, i) => ({ trackId: id, fileName: 'x.flac', values: [`Read ${i + 1}`], changes: { title: `Read ${i + 1}` } })) })
    }
    if (path === '/api/tracks/rename') {
      const { trackIds } = req.postDataJSON() as { trackIds: string[] }
      renamed++
      return json(route, { results: trackIds.map((id) => ({ trackId: id, fileName: 'x.flac', outcome: 'Saved', reason: null, canSaveInCoral: false })), saved: trackIds.length, canUndo: true, albumMoves: [] })
    }
    if (path === '/api/tracks/tags/undo') { undone++; return json(route, { results: [], saved: 0, canUndo: false }) }
    if (path === '/api/tracks/tags' && req.method() === 'PATCH') {
      const body = req.postDataJSON() as (typeof saved)[number]
      saved.push(body)
      return json(route, await save(body))
    }
    return route.fulfill({ status: 404, json: { error: 'Not mocked' } })
  })
  return { saved, undone: () => undone, renamed: () => renamed }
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

test('tag to filename shows and saves what the server will do', async ({ page }) => {
  await editor(page, all)
  await open(page)
  await page.getByRole('button', { name: 'Tag to filename' }).click()
  await expect(page.getByText('Server 1.flac')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Rename 3 files' })).toBeEnabled()
  await expect(page.getByText('Coral does not change .cue files.')).toBeVisible()

  // A name Windows keeps for a device is refused at once
  await page.getByRole('textbox', { name: 'Template' }).fill('nul')
  await expect(page.getByText('Windows cannot use nul as a name.')).toBeVisible()

  // A name a file in the folder already has: only the server knows, and Rename stays off
  await page.getByRole('textbox', { name: 'Template' }).fill('{album}')
  await expect(page.getByText('Some files would get the same name.')).toBeVisible()
  await expect(page.getByRole('button', { name: /^Rename/ })).toBeDisabled()
})

test('filename to tag saves the values the server read', async ({ page }) => {
  const server = await editor(page, all)
  await open(page)
  await page.getByRole('button', { name: 'Filename to tag' }).click()
  await page.getByRole('textbox', { name: 'Template' }).fill('{title}')
  const save = page.getByRole('button', { name: 'Save', exact: true })
  await expect(save).toBeEnabled()
  await save.click()
  await expect.poll(() => server.saved.length).toBe(1)
  expect(server.saved[0].tracks.map((t) => t.tags)).toEqual([{ title: 'Read 1' }, { title: 'Read 2' }, { title: 'Read 3' }])
})

test('typed values stay across tabs, and closing with changes asks first', async ({ page }) => {
  await editor(page, all)
  await open(page)
  const genre = page.getByRole('textbox', { name: 'Genre', exact: true })
  await genre.fill('Dub')
  await page.getByRole('button', { name: 'Tag to filename' }).click()
  // Esc closes the templates menu first, and the editor stays
  await page.getByRole('button', { name: 'Templates' }).click()
  await expect(page.getByRole('menu', { name: 'Templates' })).toBeVisible()
  await page.keyboard.press('Escape')
  await expect(page.getByRole('menu', { name: 'Templates' })).toBeHidden()
  await expect(page.getByRole('dialog', { name: 'Low Tide' })).toBeVisible()
  await page.getByRole('button', { name: 'Tags', exact: true }).click()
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

test('tags typed on another tab stay after a rename', async ({ page }) => {
  const server = await editor(page, all)
  await open(page)
  await page.getByRole('textbox', { name: 'Genre', exact: true }).fill('Dub')
  await page.getByRole('button', { name: 'Tag to filename' }).click()
  await page.getByRole('button', { name: 'Rename 3 files' }).click()
  await expect.poll(() => server.renamed()).toBe(1)

  // The editor stays, back on Tags with the typed genre, and Save saves it
  await expect(page.getByRole('textbox', { name: 'Genre', exact: true })).toHaveValue('Dub')
  await page.getByRole('button', { name: 'Save', exact: true }).click()
  await expect.poll(() => server.saved.length).toBe(1)
  expect(server.saved[0].tracks.map((t) => t.tags)).toEqual([{ genre: 'Dub' }, { genre: 'Dub' }, { genre: 'Dub' }])
})
