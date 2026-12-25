import type { Page } from '@playwright/test'
import { expect, gpuStatus, real, test } from './mock-api.ts'
import type { MockServer } from './mock-api.ts'

// First setup, step 2: the wizard on the page. It has no offline card: when the server goes away, Can't reach takes
// the form's place, and the picked folders are there when it is back.
test.skip(real, 'needs a server that asks for setup')

async function stepTwo(page: Page, server: MockServer) {
  server.setup = true
  await page.goto('/')
  await page.getByRole('textbox', { name: 'Username' }).fill('admin')
  await page.getByRole('textbox', { name: 'Password' }).fill('secret')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByRole('heading', { name: 'Add your music' })).toBeVisible()
}
async function pick(page: Page, path: string) {
  await page.getByRole('textbox', { name: 'Folder' }).fill(path)
  await page.getByRole('textbox', { name: 'Folder' }).press('Enter')
}
const list = (page: Page) => page.getByRole('list', { name: 'Your folders' }).getByRole('listitem')
const cantReach = (page: Page) => page.getByRole('heading', { name: 'Can’t reach Coral' })
const done = (page: Page) => page.getByRole('button', { name: 'Done' })
/** The proxy's answer for a server that is away, for these paths. Returns how it comes back. */
async function away(page: Page, re: RegExp) {
  const paths = (u: URL) => re.test(u.pathname)
  await page.route(paths, (r) => r.fulfill({ status: 502 }))
  return () => page.unroute(paths)
}

test('Done adds the folders and opens Home with the scan', async ({ page, server }) => {
  await stepTwo(page, server)
  await expect(done(page)).toBeDisabled()
  await page.getByRole('option', { name: '/' }).click()
  await page.getByRole('option', { name: 'music' }).click()
  await page.getByRole('button', { name: 'Add', exact: true }).click()
  await expect(list(page)).toContainText('/music')
  server.empty = true
  server.setup = false
  await page.getByRole('textbox', { name: 'Folder' }).press('Enter')   // the field is empty: Enter is Done
  await expect(page.locator('.scan-card')).toContainText('Waiting to scan')
  await expect(page.locator('.no-music')).toHaveCount(0)
  expect(server.batches).toEqual([[{ path: '/music', albumsWithoutName: 'FolderName' }]])
})

test('Add music later opens Home and adds nothing', async ({ page, server }) => {
  await stepTwo(page, server)
  await pick(page, '/music')
  await expect(list(page)).toHaveCount(1)
  server.empty = true
  server.setup = false
  await page.getByRole('button', { name: 'Add music later' }).click()
  await expect(page.locator('.no-music').getByRole('heading', { name: 'Add your music' })).toBeVisible()
  expect(server.batches).toEqual([])
})

test('the server goes away while a folder is counted: the list is there when it is back', async ({ page, server }) => {
  await stepTwo(page, server)
  server.counting = true
  await pick(page, '/music')
  await expect(list(page)).toContainText('Counting · 3,165')
  const isBack = await away(page, /^\/api\//)
  await expect(cantReach(page)).toBeVisible()
  await isBack()
  await expect(list(page)).toContainText('Counting · 3,165')
})

for (const added of [true, false]) {
  test(`Done gets no answer, and the folders are ${added ? '' : 'not '}in Coral when the server is back`, async ({ page, server }) => {
    await stepTwo(page, server)
    await pick(page, '/music')
    await expect(list(page)).toContainText('4,009 tracks')
    const isBack = await away(page, /^\/api\/(music-folders\/batch|Auth\/status)$/)
    await done(page).click()
    await expect(cantReach(page)).toBeVisible()
    if (added) {
      const id = '00000000-0000-4000-8000-0000000000f1'
      server.folders = [{ id, path: '/music', trackCount: 0, lastScan: '0001-01-01T00:00:00', albumsWithoutName: 'FolderName', scanHeld: true }]
      server.gpu = gpuStatus('Available', { heldScans: 1 })
      server.setup = false
    }
    await isBack()
    await page.getByRole('button', { name: 'Try again' }).click()
    if (added) {
      await expect(page.locator('.scan-card')).toContainText('Waiting to scan')
      await expect(page.getByRole('heading', { name: 'Use your GPU?' })).toBeVisible()
    } else {
      await expect(list(page)).toContainText('/music')
      await expect(page.getByText('Couldn’t reach the server.')).toHaveCount(0)
      await expect(done(page)).toBeEnabled()
    }
  })
}

test('after Done the first problem is in view and has the focus, also in a list longer than its box', { tag: '@firefox' }, async ({ page, server }) => {
  await stepTwo(page, server)
  for (let i = 1; i <= 8; i++) await pick(page, `/m/${i}`)
  await expect(list(page)).toHaveCount(8)
  server.problems = [6, 7, 8].map((i) => ({ path: `/m/${i}`, reason: 'CantOpen' as const, message: `Coral can’t open /m/${i}.` }))
  await expect(list(page).nth(5)).not.toBeInViewport()
  await done(page).click()
  await expect(list(page).nth(5).getByText('Coral can’t open /m/6.')).toBeInViewport({ ratio: 1 })
  await expect(list(page).nth(5)).toBeFocused()
})

test('Enter on “Unknown Album” adds the folder in the field', async ({ page, server }) => {
  await stepTwo(page, server)
  await pick(page, '/music')
  await page.getByRole('textbox', { name: 'Folder' }).fill('/srv')
  await page.getByRole('radio', { name: 'Unknown Album' }).check()
  await page.keyboard.press('Enter')
  await expect(list(page)).toHaveCount(2)
  expect(server.batches).toEqual([])
})
