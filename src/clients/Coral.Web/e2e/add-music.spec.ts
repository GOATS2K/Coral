import type { Locator, Page } from '@playwright/test'
import { expect, pickFolders, real, scanOf, test } from './mock-api.ts'

// The wizard that adds music, as the dialog in Settings › Music folders and on Home. setup.spec.ts has the first setup.
test.skip(real, 'adds music folders')

const wizard = (page: Page) => page.getByRole('dialog', { name: 'Add your music' })
const field = (page: Page) => wizard(page).getByRole('textbox', { name: 'Folder' })
const list = (page: Page) => wizard(page).getByRole('list', { name: 'Your folders' }).getByRole('listitem')
const button = (page: Page, name: string) => wizard(page).getByRole('button', { name, exact: true })
const folder = (page: Page, name: string) => wizard(page).getByRole('option', { name, exact: true })
const inCoral = (path: string, i = 1) => ({
  id: `00000000-0000-4000-8000-0000000000f${i}`, path, trackCount: 300, lastScan: '2026-12-10T12:00:00Z', albumsWithoutName: 'FolderName' as const, scanHeld: false,
})

test('the folder list goes down and up to the drives', async ({ page }) => {
  await pickFolders(page)
  await expect(wizard(page).getByRole('button', { name: 'Up one folder' })).toHaveCount(0)
  await folder(page, '/').click()
  await folder(page, 'music').click()
  await expect(field(page)).toHaveValue('/music')
  await folder(page, 'new').click()
  await expect(wizard(page)).toContainText('No folders in here.')
  for (const path of ['/music', '/', '']) {
    await button(page, 'Up one folder').click()
    await expect(field(page)).toHaveValue(path)
  }
  await expect(folder(page, '/')).toBeVisible()
})

test('a Windows server’s drives and folders', async ({ page, server }) => {
  server.os = 'Windows'
  server.disk = { '': ['C:', 'D:'], 'C:': ['C:\\Music'], 'C:\\Music': [] }
  server.folders = [inCoral('C:\\Music')]
  await pickFolders(page)
  await folder(page, 'C:').click()
  await folder(page, 'Music').click()
  await expect(field(page)).toHaveValue('C:\\Music')
  await expect(button(page, 'In Coral')).toBeDisabled()
  await field(page).fill('c:/music/')
  await expect(button(page, 'In Coral')).toBeDisabled()
  await field(page).fill('C:\\Music')
  await button(page, 'Up one folder').click()
  await expect(field(page)).toHaveValue('C:')
  await button(page, 'Up one folder').click()
  await expect(folder(page, 'D:')).toBeVisible()
})

test('a typed folder is listed once after the typing; a closed or missing one says why', async ({ page, server }) => {
  await pickFolders(page)
  const asked = server.count(/list-directories$/)
  await field(page).pressSequentially('/music', { delay: 20 })
  await expect(folder(page, 'big')).toBeVisible()
  expect(asked()).toBe(1)
  await field(page).fill('/root')
  await expect(wizard(page)).toContainText('Coral can’t open this folder.')
  await expect(button(page, 'Up one folder')).toBeVisible()
  await field(page).fill('/nope')
  await expect(wizard(page)).toContainText('That folder doesn\'t exist on the server.')
})

test('the folder list comes when the server is back', async ({ page, server }) => {
  server.fail(/root-directories$/, 502)
  await pickFolders(page)
  await expect(wizard(page)).toContainText('Couldn’t reach the server.')
  await expect(folder(page, '/')).toBeVisible()
})

test('Enter adds the folder to the list, and does nothing for one that is there or in Coral', { tag: '@firefox' }, async ({ page, server }) => {
  server.folders = [inCoral('/srv/Music')]
  await pickFolders(page)
  await expect(button(page, 'Done')).toBeDisabled()
  await field(page).fill('/music')
  await field(page).press('Enter')
  await expect(field(page)).toHaveValue('')
  await expect(list(page)).toHaveCount(1)
  for (const [path, label] of [['/music/', 'Added'], ['/srv/Music', 'In Coral']]) {
    await field(page).fill(path)
    await expect(button(page, label)).toBeDisabled()
    await field(page).press('Enter')
    await expect(field(page)).toHaveValue(path)
  }
  // Linux: another case is another folder
  await field(page).fill('/Music')
  await expect(button(page, 'Add')).toBeEnabled()
  await expect(list(page)).toHaveCount(1)
  expect(server.batches).toEqual([])
})

test('counts, then Done adds every folder with its choice in one call, and the rows show the scan', async ({ page, server }) => {
  await pickFolders(page, '/music')
  await expect(list(page)).toContainText('Counting · 3,165')
  await expect(list(page)).toContainText('4,009 tracks')
  const asked = server.counted.length
  server.counting = true
  await field(page).fill('/srv')
  await wizard(page).getByRole('radio', { name: 'Unknown Album' }).check()
  await button(page, 'Add').click()
  await expect(list(page).nth(1)).toContainText('Counting · 3,165')
  expect(server.counted.filter((p) => p === '/music')).toHaveLength(asked)
  // Done doesn't wait for the count. A double click sends one call.
  await button(page, 'Done').dblclick()
  await expect(wizard(page)).toHaveCount(0)
  expect(server.batches).toEqual([[{ path: '/music', albumsWithoutName: 'FolderName' }, { path: '/srv', albumsWithoutName: 'UnknownAlbum' }]])
  for (const path of ['/music', '/srv']) await expect(page.getByRole('button', { name: `${path} Waiting to scan` })).toBeVisible()
  const counts = server.counted.length
  await page.waitForResponse((r) => r.url().endsWith('/api/music-folders'))
  expect(server.counted).toHaveLength(counts)
})

test('Cancel and Esc add nothing, and ✕ takes a folder off the list', async ({ page, server }) => {
  await pickFolders(page, '/music', '/srv')
  await button(page, 'Remove /music').click()
  await expect(list(page)).toHaveCount(1)
  await expect(list(page)).toContainText('/srv')
  await button(page, 'Cancel').click()
  await expect(wizard(page)).toHaveCount(0)
  await pickFolders(page, '/music')
  await page.keyboard.press('Escape')
  await expect(wizard(page)).toHaveCount(0)
  await expect(page.locator('.set-card.folders')).not.toContainText('/music')
  expect(server.batches).toEqual([])
})

test('problems show at their folders, and the list stays', async ({ page, server }) => {
  await pickFolders(page, '/srv', '/srv/Music', '/mnt', '/gone')
  server.countErrors['/gone'] = 'That folder doesn\'t exist on the server.'
  await expect(list(page).nth(3)).toContainText('That folder doesn\'t exist on the server.')
  server.problems = [
    { path: '/srv/Music', reason: 'InsideMusicFolder', message: 'This folder is inside /srv, which is also in the list.' },
    { path: '/mnt', reason: 'CantOpen', message: 'Coral can’t open this folder.' },
  ]
  await button(page, 'Done').click()
  await expect(list(page).nth(1)).toContainText('This folder is inside /srv')
  await expect(list(page).nth(2)).toContainText('Coral can’t open this folder.')
  await expect(list(page).nth(0)).toContainText('4,009 tracks')
  await expect(list(page)).toHaveCount(4)
  // One of the two is gone: that problem too. The folder that can't be opened keeps its line.
  await button(page, 'Remove /srv').click()
  await expect(list(page).nth(0)).toContainText('4,009 tracks')
  await expect(list(page).nth(1)).toContainText('Coral can’t open this folder.')
  // Any other failure shows above the buttons
  await page.route((u) => u.pathname === '/api/music-folders/batch', (r) => r.fulfill({ status: 500, json: { error: 'Something went wrong.' } }))
  await button(page, 'Done').click()
  await expect(wizard(page).getByRole('alert')).toHaveText('Something went wrong.')
  await expect(list(page)).toHaveCount(3)
})

test('Combine takes the folders inside into this one with the next Done', async ({ page, server }) => {
  await pickFolders(page, '/music', '/srv')
  const contains = (message: string, folders?: string[]) => ({ path: '/music', reason: 'ContainsMusicFolder' as const, message, folders })
  // Folders that overlap can't be combined: the line alone
  server.problems = [contains('Coral already has /music/House, which is inside this folder.')]
  await button(page, 'Done').click()
  await expect(list(page).nth(0)).toContainText('Coral already has /music/House, which is inside this folder.')
  await expect(button(page, 'Combine')).toHaveCount(0)

  server.problems = [contains('Coral already has /music/House, which is inside this folder.', ['/music/House'])]
  await button(page, 'Done').click()
  await button(page, 'Combine').click()
  await expect(list(page).nth(0)).toContainText('Coral combines it with House. Plays, favourites and playlists stay.')
  await expect(list(page).nth(0)).toContainText('4,009 tracks')
  await expect(button(page, 'Done')).toBeFocused()

  // Another folder came meanwhile: asked again
  server.problems = [contains('Coral already has 2 folders inside this folder.', ['/music/House', '/music/Techno'])]
  await button(page, 'Done').click()
  await expect(list(page).nth(0)).toContainText('Coral already has 2 folders inside this folder.')
  await expect(list(page).nth(0)).not.toContainText('Coral combines')
  await button(page, 'Combine').click()
  await expect(list(page).nth(0)).toContainText('Coral combines it with 2 folders. Plays, favourites and playlists stay.')
  server.problems = []
  await button(page, 'Done').click()
  await expect(wizard(page)).toHaveCount(0)
  expect(server.batches.map((b) => b.map((f) => f.combineWith))).toEqual([
    [undefined, undefined], [undefined, undefined], [['/music/House'], undefined], [['/music/House', '/music/Techno'], undefined],
  ])
})

test('✕ takes a folder with Combine off the list', async ({ page, server }) => {
  await pickFolders(page, '/music')
  server.problems = [{ path: '/music', reason: 'ContainsMusicFolder', message: 'Coral already has /music/House, which is inside this folder.', folders: ['/music/House'] }]
  await button(page, 'Done').click()
  await button(page, 'Combine').click()
  await button(page, 'Remove /music').click()
  await expect(list(page)).toHaveCount(0)
  expect(server.batches).toHaveLength(1)
})

test('Enter on “Unknown Album” adds the folder in the field', { tag: '@firefox' }, async ({ page, server }) => {
  await pickFolders(page, '/music')
  await field(page).fill('/srv')
  await wizard(page).getByRole('radio', { name: 'Unknown Album' }).check()
  await page.keyboard.press('Enter')
  await expect(list(page)).toHaveCount(2)
  await expect(field(page)).toHaveValue('')
  expect(server.batches).toEqual([])
  await button(page, 'Done').click()
  await expect(wizard(page)).toHaveCount(0)
  expect(server.batches[0]).toContainEqual({ path: '/srv', albumsWithoutName: 'UnknownAlbum' })
})

for (const added of [true, false]) {
  test(`Done gets no answer and the folders are ${added ? '' : 'not '}in Coral`, async ({ page, server }) => {
    await pickFolders(page, '/music')
    await page.route((u) => u.pathname === '/api/music-folders/batch', (r) => {
      if (added) server.folders = [{ ...inCoral('/music'), trackCount: 0, pendingScan: scanOf('00000000-0000-4000-8000-0000000000f1', {}) }]
      return r.fulfill({ status: 502 })
    })
    await button(page, 'Done').click()
    if (added) {
      await expect(wizard(page)).toHaveCount(0)
      await expect(page.getByRole('button', { name: '/music Waiting to scan' })).toBeVisible()
    } else {
      await expect(wizard(page).getByRole('alert')).toHaveText('Couldn’t reach the server.')
      await expect(list(page)).toContainText('/music')
    }
  })
}

test('a click on a folder changes its albums without a name', async ({ page, server }) => {
  server.folders = [inCoral('/music')]
  await page.goto('/settings/folders')
  await page.getByRole('button', { name: '/music 300 tracks' }).click()
  const dialog = page.getByRole('dialog', { name: 'Music folder' })
  await expect(dialog.getByRole('button', { name: 'Save' })).toBeDisabled()
  await expect(dialog.getByRole('button', { name: 'Cancel' })).toBeFocused()
  await dialog.getByRole('radio', { name: 'Unknown Album' }).check()
  server.folders = []
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(dialog.getByRole('alert')).toHaveText('Coral doesn’t have this music folder.')
  server.folders = [inCoral('/music')]
  await dialog.getByRole('button', { name: 'Save' }).click()
  await expect(dialog).toHaveCount(0)
  await expect(page.getByRole('button', { name: '/music Waiting to scan' })).toBeVisible()
  expect(server.changes.at(-1)).toEqual({ albumsWithoutName: 'UnknownAlbum' })
})

test('in a low window the folder list gives way and the buttons stay in view', { tag: '@firefox' }, async ({ page }) => {
  await page.setViewportSize({ width: 1280, height: 560 })
  await pickFolders(page, '/music', '/srv')
  await field(page).fill('/srv/Music')
  await expect(wizard(page).getByRole('radio', { name: 'Unknown Album' })).toBeInViewport({ ratio: 1 })
  await expect(button(page, 'Done')).toBeInViewport({ ratio: 1 })
  const box = await wizard(page).boundingBox()
  expect(box?.y).toBeGreaterThanOrEqual(0)
  expect((box?.y ?? 0) + (box?.height ?? 0)).toBeLessThanOrEqual(560)
  expect((await wizard(page).locator('.af-browse').boundingBox())?.height).toBeLessThan(216)
})

test('Home’s button opens the wizard over Home, and Done shows the scan', async ({ page, server }) => {
  server.empty = true
  await page.goto('/')
  await page.getByRole('button', { name: 'Add a music folder' }).click()
  await button(page, 'Cancel').click()
  await expect(page.locator('.no-music')).toBeVisible()
  await page.getByRole('button', { name: 'Add a music folder' }).click()
  await field(page).fill('/music')
  await field(page).press('Enter')
  await field(page).press('Enter')
  await expect(page.locator('.scan-card')).toContainText('Waiting to scan')
  await expect(page.locator('.no-music')).toHaveCount(0)
})

const problemAt = (path: string) => ({ path, reason: 'CantOpen' as const, message: `Coral can’t open ${path}.` })

/** Holds the answer to a method on these paths until released. */
async function holdAnswer(page: Page, method: string, path: RegExp) {
  let release = () => {}
  const held = new Promise<void>((done) => { release = done })
  let asked = 0
  await page.route((u) => path.test(u.pathname), async (r) => {
    if (r.request().method() !== method) return r.fallback()
    asked++
    await held
    return r.fallback()
  })
  return { release: () => release(), asked: () => asked }
}

test('Esc and a click outside never close the wizard while Done waits, however often', { tag: '@firefox' }, async ({ page, server }) => {
  await pickFolders(page, '/music')
  server.problems = [problemAt('/music')]
  const answer = await holdAnswer(page, 'POST', /music-folders\/batch$/)
  await button(page, 'Done').click()
  await expect.poll(answer.asked).toBe(1)
  for (let i = 0; i < 3; i++) await page.keyboard.press('Escape')
  await page.mouse.click(4, 4)
  await expect(wizard(page)).toBeVisible()
  answer.release()
  await expect(list(page)).toContainText('Coral can’t open /music.')
  // Answered: one Esc closes it, and the row opens a new one.
  await page.keyboard.press('Escape')
  await expect(wizard(page)).toHaveCount(0)
  await page.getByRole('button', { name: 'Add a music folder' }).click()
  await expect(wizard(page)).toBeVisible()
})

test('after Done the first problem is in view and has the focus, in a long list and a low window', { tag: '@firefox' }, async ({ page, server }) => {
  await page.setViewportSize({ width: page.viewportSize()?.width ?? 1280, height: 560 })
  const paths = Array.from({ length: 20 }, (_, i) => `/m/${i + 1}`)
  await pickFolders(page, ...paths)
  const bad = 17
  server.problems = paths.slice(bad).map(problemAt)
  // Again: the same problem is shown again.
  for (let i = 0; i < 2; i++) {
    await wizard(page).getByRole('list', { name: 'Your folders' }).evaluate((l) => l.scrollTo(0, 0))
    await expect(list(page).nth(bad)).not.toBeInViewport()
    await button(page, 'Done').click()
    await expect(list(page).nth(bad)).toBeFocused()
    await expect(list(page).nth(bad).getByText(`Coral can’t open ${paths[bad]}.`)).toBeInViewport({ ratio: 1 })
  }
  // In a low window the list doesn't grow for the errors: the server's folders need the room.
  const box = await wizard(page).getByRole('list', { name: 'Your folders' }).boundingBox()
  expect(box?.height).toBeCloseTo(88, 0)
  // Screen readers say the focused row, and nothing says it a second time.
  await expect(list(page).nth(bad)).toHaveAccessibleName(`${paths[bad]} Coral can’t open ${paths[bad]}.`)
  await expect(wizard(page).locator('[aria-live], [role=alert], [role=status]')).toHaveCount(0)
})

test('quotation marks around a path come off, for the list, the count and Done', async ({ page, server }) => {
  server.os = 'Windows'
  server.disk = { '': ['C:'], 'C:\\Music': ['C:\\Music\\New'], 'C:\\Music\\New': [] }
  server.folders = [inCoral('C:\\Old')]
  await pickFolders(page)
  await field(page).fill('"C:\\Old"')
  await expect(button(page, 'In Coral')).toBeDisabled()
  await field(page).fill(' "C:\\Music" ')
  await expect(folder(page, 'New')).toBeVisible()
  await field(page).press('Enter')
  await expect(list(page)).toContainText('4,009 tracks')
  // Only the marks: there is no folder to add, and the field isn't empty.
  await field(page).fill('""')
  await field(page).press('Enter')
  await expect(list(page)).toHaveCount(1)
  await field(page).fill('')
  await button(page, 'Done').click()
  await expect(wizard(page)).toHaveCount(0)
  expect(new Set(server.counted)).toEqual(new Set(['C:\\Music']))
  expect(server.batches[0].map((f) => f.path)).toEqual(['C:\\Music'])
})

test('a long path keeps the folder’s own name, in the wizard, in Settings and in “Music folder”', { tag: '@firefox' }, async ({ page, server }) => {
  const name = 'Break & Total Science - Gun Finger & Acquiesce (2022) [WEB FLAC]'
  const path = `/mnt/volumes/backup/music/lossless/albums/drum and bass/singles/${name}`
  server.folders = [inCoral(path)]
  const whole = async (place: Locator) => {
    const shown = place.locator('.folder-path')
    await expect(shown).toHaveAttribute('title', path)
    await expect(shown.locator('.name')).toHaveText(`/${name}`)
    // The name is whole and inside its row; the folders above it are cut.
    expect(await shown.evaluate((e) => {
      const n = e.querySelector('.name') as HTMLElement, a = e.querySelector('.above') as HTMLElement
      const outer = e.getBoundingClientRect(), inner = n.getBoundingClientRect()
      return { name: n.scrollWidth <= n.clientWidth && inner.right <= outer.right + 1 && inner.bottom <= outer.bottom + 1, cut: a.scrollWidth > a.clientWidth }
    })).toEqual({ name: true, cut: true })
  }
  await page.goto('/settings/folders')
  const row = page.getByRole('button', { name: `${path} 300 tracks` })
  await whole(row)
  await row.click()
  await whole(page.getByRole('dialog', { name: 'Music folder' }))
  await page.keyboard.press('Escape')
  server.folders = []
  await pickFolders(page, path)
  await whole(list(page))
})
