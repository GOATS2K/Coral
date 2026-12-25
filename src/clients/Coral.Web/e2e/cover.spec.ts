import type { Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// The cover of an album: seen large by everyone, added, replaced and removed by admins, on the album page and over the
// tag editor.

test.beforeEach(() => test.skip(real, 'saves only against the fake library'))

const lowTide = albums[0]
const url = `/api/albums/${lowTide.id}/cover`

/** Two small pictures of one colour, made in the page. */
const picture = (page: Page, colour: string) => page.evaluate((c) => {
  const canvas = document.createElement('canvas')
  canvas.width = canvas.height = 40
  const g = canvas.getContext('2d')!
  g.fillStyle = c
  g.fillRect(0, 0, 40, 40)
  return canvas.toDataURL('image/png').split(',')[1]
}, colour)

type Answer = { status?: number; json: unknown }
const saved = { results: [], saved: 3, canUndo: true, albumMoves: [], saveId: 'save-1' }

/** The cover's routes. Low Tide has a cover; each save's fields are kept, and `answer` answers it. */
async function coverServer(page: Page, answer: (n: number) => Answer = () => ({ json: saved }), folder = true) {
  const saves: Record<string, string>[] = []
  let undone = 0
  const red = Buffer.from(await picture(page, 'red'), 'base64')
  await page.route('**/fake-cover*', (route) => route.fulfill({ body: red, contentType: 'image/png' }))
  await page.route((u) => u.pathname === `/api/albums/${lowTide.id}`, (route) => {
    const artworks = { small: '/fake-cover', medium: '/fake-cover', original: '/fake-cover', colors: [] }
    return route.fulfill({ json: { ...lowTide, artworks } })
  })
  await page.route((u) => u.pathname === url, async (route) => {
    if (route.request().method() === 'GET') return route.fulfill({ json: { folder } })
    const body = route.request().postDataBuffer()!.toString('latin1')
    const fields: Record<string, string> = {}
    for (const m of body.matchAll(/name="(\w+)"[^\r]*\r\n(?:Content-Type: ([^\r]*)\r\n)?\r\n([^\r]*)/g)) fields[m[1]] = m[2] ?? m[3]
    saves.push(fields)
    return route.fulfill(answer(saves.length))
  })
  await page.route('**/api/tracks/tags/undo', (route) => { undone++; return route.fulfill({ json: { results: [], saved: 0, canUndo: false, albumMoves: [] } }) })
  return { saves, undone: () => undone }
}

const view = (page: Page) => page.getByRole('dialog', { name: 'Low Tide', exact: true })
const pick = async (page: Page, colour = 'blue') =>
  view(page).locator('input[type=file]').setInputFiles({ name: 'new.png', mimeType: 'image/png', buffer: Buffer.from(await picture(page, colour), 'base64') })
async function openCover(page: Page) {
  await page.goto(`/albums/${lowTide.id}`)
  await page.getByRole('button', { name: 'Cover of Low Tide' }).click()
  await expect(view(page)).toBeVisible()
}

test('a picked picture is saved for the album, and Undo takes it back', async ({ page }) => {
  const s = await coverServer(page)
  await openCover(page)
  await pick(page)
  await expect(view(page).getByText(/^40 × 40 · /)).toBeVisible()
  await view(page).getByRole('radio', { name: 'Folder' }).click()
  await view(page).getByRole('button', { name: 'Save cover' }).click()

  await expect(page.getByText('Saved the cover.')).toBeVisible()
  await expect(page.getByRole('dialog')).toHaveCount(0)
  expect(s.saves).toEqual([{ SaveTo: 'Folder', Picture: 'image/png' }])
  await page.getByRole('button', { name: 'Undo' }).click()
  await expect.poll(() => s.undone()).toBe(1)

  // The next time it starts at Files again
  await page.getByRole('button', { name: 'Cover of Low Tide' }).click()
  await pick(page)
  await expect(view(page).getByRole('radio', { name: 'Files' })).toBeChecked()
})

for (const how of ['drop', 'paste'] as const) {
  test(`a picture can be added by ${how}`, { tag: '@firefox' }, async ({ page }) => {
    const s = await coverServer(page)
    await openCover(page)
    await page.evaluate(([data, kind]) => {
      const files = new DataTransfer()
      files.items.add(new File([Uint8Array.from(atob(data), (c) => c.charCodeAt(0))], 'new.png', { type: 'image/png' }))
      // Firefox takes no clipboardData for an event made by a script
      const event = new Event(kind, { bubbles: true, cancelable: true })
      Object.defineProperty(event, kind === 'drop' ? 'dataTransfer' : 'clipboardData', { value: files })
      window.dispatchEvent(event)
    }, [await picture(page, 'blue'), how])
    await expect(view(page).getByRole('img', { name: 'New cover' })).toBeVisible()
    await view(page).getByRole('button', { name: 'Save cover' }).click()
    await expect.poll(() => s.saves).toEqual([{ SaveTo: 'Files', Picture: 'image/png' }])
  })
}

test('Cancel in the file picker keeps the dialog and the picture picked before', { tag: '@firefox' }, async ({ page }) => {
  await coverServer(page)
  await openCover(page)
  await pick(page)
  await expect(view(page).getByRole('img', { name: 'New cover' })).toBeVisible()
  // What the browser sends when its picker is cancelled
  await view(page).locator('input[type=file]').dispatchEvent('cancel', { bubbles: true })
  await page.evaluate(() => new Promise((done) => requestAnimationFrame(() => requestAnimationFrame(done))))
  await expect(view(page).getByRole('img', { name: 'New cover' })).toBeVisible()
})

test('Remove sends no picture; Folder is offered only when the album is alone there', async ({ page }) => {
  const s = await coverServer(page, undefined, false)
  await openCover(page)
  await view(page).getByRole('button', { name: 'Remove' }).click()
  await expect(view(page).getByText('The cover will be removed.')).toBeVisible()
  await expect(view(page).getByRole('radio', { name: 'Folder' })).toHaveCount(0)
  await view(page).getByRole('radio', { name: 'Only Coral' }).click()
  await view(page).getByRole('button', { name: 'Save cover' }).click()
  await expect.poll(() => s.saves).toEqual([{ SaveTo: 'Coral' }])
})

test('what goes wrong is said in the dialog, which stays open', async ({ page }) => {
  const s = await coverServer(page, (n) => (n === 1 ? { status: 409, json: { error: 'The change could not be saved.' } } : { json: saved }))
  await openCover(page)
  await view(page).locator('input[type=file]').setInputFiles({ name: 'notes.txt', mimeType: 'text/plain', buffer: Buffer.from('notes') })
  await expect(view(page).getByRole('alert')).toHaveText('This file is not a picture.')
  const large = Buffer.concat([Buffer.from(await picture(page, 'blue'), 'base64'), Buffer.alloc(15 * 1024 * 1024)])
  await view(page).locator('input[type=file]').setInputFiles({ name: 'large.png', mimeType: 'image/png', buffer: large })
  await expect(view(page).getByRole('alert')).toHaveText('This picture is too large.')
  expect(s.saves).toHaveLength(0)
  await pick(page)
  await expect(view(page).getByRole('alert')).toHaveCount(0)
  const save = view(page).getByRole('button', { name: 'Save cover' })
  await save.click()
  await expect(view(page).getByRole('alert')).toHaveText('The change could not be saved.')
  await save.click()
  await expect(page.getByText('Saved the cover.')).toBeVisible()
  expect(s.saves).toHaveLength(2)
})

test('Save in Coral for a file that failed joins the first save, and its error is on the file’s line', async ({ page }) => {
  const id = lowTide.tracks[0].id
  const s = await coverServer(page, (n) => [
    { json: { ...saved, saved: 2, results: [{ trackId: id, fileName: '01.flac', outcome: 'NotSaved', reason: 'This file is read-only.', canSaveInCoral: true }] } },
    { status: 409, json: { error: 'The last change is not done yet. Coral tries again.' } },
    { json: saved },
  ][n - 1])
  await openCover(page)
  await pick(page)
  await view(page).getByRole('button', { name: 'Save cover' }).click()
  const failed = page.getByRole('dialog', { name: '1 file not saved' })
  const line = failed.getByRole('listitem')
  await expect(line).toContainText('This file is read-only.')
  await line.getByRole('button', { name: 'Save in Coral' }).click()
  await expect(line).toContainText('The last change is not done yet. Coral tries again.')
  await line.getByRole('button', { name: 'Save in Coral' }).click()
  await expect(line).toHaveCount(0)
  expect(s.saves[2]).toEqual({ SaveTo: 'Coral', Picture: 'image/png', TrackIds: id, SaveId: 'save-1' })
})

test('from one track in the tag editor, the cover is for all tracks, and what is typed stays', async ({ page }) => {
  const s = await coverServer(page)
  // Each cover save writes the file, so it has a new stamp
  let fileTitle = 'Low Tide 1'
  await page.route('**/api/tracks/tags/read', (route) => route.fulfill({ json: [{
    trackId: lowTide.tracks[0].id, fileName: '01.flac', folder: '', format: 'FLAC', writable: true, notWritable: null, appData: [], stamp: `${s.saves.length}:1`,
    tags: [{ key: 'title', value: fileTitle, coralOnly: false, fileValue: null, count: 1 }, { key: 'album', value: 'Low Tide', coralOnly: false, fileValue: null, count: 1 }],
  }] }))
  await page.route('**/api/tracks/tags/settings', (route) => route.fulfill({ json: { saveTo: 'Files', recentNameTemplates: [] } }))
  await page.route('**/api/tracks/tags/credits/preview', (route) => route.fulfill({ json: [] }))
  await page.goto(`/albums/${lowTide.id}`)
  await expect(async () => {
    const item = page.getByRole('menuitem', { name: 'Edit tags' })
    if (!await item.isVisible()) await page.getByText('Low Tide 1', { exact: true }).first().click({ button: 'right' })
    await item.click({ timeout: 1000 })
  }).toPass()
  const title = page.getByRole('textbox', { name: 'Title', exact: true })
  await title.fill('Typed')
  await page.getByRole('button', { name: 'Cover', exact: true }).click()
  await expect(view(page).getByText('This cover is for all 3 tracks.')).toBeVisible()
  // Esc is for the cover alone: the editor under it stays open, with no question about what was typed
  await page.keyboard.press('Escape')
  await expect(view(page)).toHaveCount(0)
  await expect(page.getByRole('dialog')).toHaveCount(1)
  await expect(title).toHaveValue('Typed')
  await page.getByRole('button', { name: 'Cover', exact: true }).click()
  await pick(page)
  await view(page).getByRole('button', { name: 'Save cover' }).click()
  await expect.poll(() => s.saves.length).toBe(1)
  await expect(view(page)).toHaveCount(0)
  await expect(title).toHaveValue('Typed')

  // The album can't be read: the cover shows, the line says so, and nothing can be changed
  await page.route((u) => u.pathname === `/api/albums/${lowTide.id}`, (route) => route.fulfill({ status: 500, json: { error: '' } }))
  await page.getByRole('button', { name: 'Cover', exact: true }).click()
  await expect(view(page).getByRole('alert')).toBeVisible()
  await expect(view(page).getByRole('button', { name: 'Replace' })).toHaveCount(0)
  await page.keyboard.press('Escape')

  // The typed tags are saved for the file as the cover save left it; not for one whose tags another app changed
  const stamps: string[] = []
  await page.route('**/api/tracks/tags', (route) => {
    stamps.push((route.request().postDataJSON() as { tracks: { stamp: string }[] }).tracks[0].stamp)
    return route.fulfill(stamps.length === 1 ? { status: 409, json: { error: 'The change could not be saved.' } } : { json: saved })
  })
  const save = page.getByRole('button', { name: 'Save', exact: true })
  await save.click()
  await expect.poll(() => stamps).toEqual(['1:1'])
  fileTitle = 'Changed elsewhere'
  await save.click()
  await expect.poll(() => stamps).toEqual(['1:1', '0:1'])
})

test('who is not an admin sees the cover and can’t change it', async ({ page, server }) => {
  server.role = 'User'
  const s = await coverServer(page)
  await openCover(page)
  await expect(view(page).getByRole('img', { name: 'Cover' })).toBeVisible()
  await expect(view(page).getByRole('button', { name: /Replace|Remove|Add/ })).toHaveCount(0)
  expect(s.saves).toHaveLength(0)
})
