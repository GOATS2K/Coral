/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { albums, expect, real, test, type MockServer } from './mock-api.ts'

// Share an album with a link: the dialog, Settings › Shared links, and what someone with the link gets.

test.beforeEach(() => test.skip(real, 'makes links to the fake library'))

const [album] = albums
const dialog = (page: Page) => page.getByRole('dialog', { name: 'Share album' })

/** Records what the page copies. `http`: a page on plain http has no clipboard API, and copies a field. */
async function watchCopies(page: Page, http: boolean) {
  await page.addInitScript((plain) => {
    const copied: string[] = []
    Object.assign(window, { copied })
    if (plain) {
      Object.defineProperty(navigator, 'clipboard', { value: undefined })
      document.addEventListener('copy', () => copied.push((document.activeElement as HTMLTextAreaElement).value))
    } else {
      Object.defineProperty(navigator, 'clipboard', { value: {
        writeText: (t: string) => { copied.push(t); return Promise.resolve() },
        write: async ([i]: ClipboardItem[]) => { copied.push(await (await i.getType('text/plain')).text()) },
      } })
    }
  }, http)
  return () => page.evaluate(() => (window as unknown as { copied: string[] }).copied)
}

async function openDialog(page: Page) {
  await page.goto(`/albums/${album.id}`)
  // On a phone, the scroll of the click can close the menu at once
  await expect(async () => {
    const item = page.getByRole('menuitem', { name: 'Share album' })
    if (await dialog(page).isVisible()) return
    if (!await item.isVisible()) await page.locator('.hero').getByRole('button', { name: /options/i }).click({ timeout: 1000 })
    await item.click({ timeout: 1000 })
    await expect(dialog(page)).toBeVisible({ timeout: 1000 })
  }).toPass()
}

function share(server: MockServer, downloads = false) {
  const { id, name, artists, type, releaseYear, createdAt, trackCount, discCount } = album
  server.links = [{ id: '00000000-0000-4000-8000-000000000551', token: 'token-1', downloads, days: null, endsAt: null,
    album: { id, name, artists, type, releaseYear, createdAt, trackCount, discCount, favorited: false } }]
}

for (const http of [false, true]) {
  test(`an admin makes a link and copies it ${http ? 'on plain http' : 'on https'}`, { tag: '@firefox' }, async ({ page, server }) => {
    const copies = await watchCopies(page, http)
    await openDialog(page)
    await dialog(page).getByRole('switch', { name: 'Allow downloads' }).click()
    await dialog(page).getByRole('button', { name: '7 days' }).click()
    expect(server.links).toHaveLength(0)
    await dialog(page).getByRole('button', { name: 'Copy link' }).click()

    await expect(page.getByText('Link copied')).toBeVisible()
    await expect(dialog(page)).toHaveCount(0)
    expect(await copies()).toEqual([`${new URL(page.url()).origin}/share/token-1`])
    expect(server.links).toMatchObject([{ downloads: true, days: 7 }])
  })
}

test('only admins share', async ({ page, server }) => {
  server.role = 'User'
  await page.goto(`/albums/${album.id}`)
  await expect(async () => {
    await page.locator('.hero').getByRole('button', { name: /options/i }).click()
    await expect(page.getByRole('menuitem', { name: 'Add to queue' })).toBeVisible({ timeout: 1000 })
  }).toPass()
  await expect(page.getByRole('menuitem', { name: 'Share album' })).toHaveCount(0)
})

test('Shared links copies a link again, changes it, and disables it with Undo', async ({ page, server }) => {
  share(server)
  const copies = await watchCopies(page, false)
  await page.goto('/settings/shared-links')
  await expect(page.getByText('No expiry')).toBeVisible()
  await page.getByRole('button', { name: `Copy the link to ${album.name}` }).click()
  await expect.poll(copies).toHaveLength(1)

  await page.getByRole('button', { name: `Link to ${album.name}`, exact: true }).click()
  await dialog(page).getByRole('switch', { name: 'Allow downloads' }).click()
  await expect.poll(() => server.links[0].downloads).toBe(true)
  await dialog(page).getByRole('button', { name: 'Cancel' }).click()
  await expect(page.getByText('No expiry · Downloads')).toBeVisible()

  await page.getByRole('button', { name: `Disable the link to ${album.name}` }).click()
  await expect(page.getByText('Link disabled')).toBeVisible()
  await expect(page.getByText('To share an album, open its menu')).toBeVisible()
  await page.getByRole('button', { name: 'Undo' }).click()
  await expect(page.getByText('No expiry · Downloads')).toBeVisible()
})

test('a visitor plays the album with calls to its link only, until it is disabled', { tag: '@firefox' }, async ({ page, server }) => {
  share(server)
  const calls: string[] = []
  page.on('request', (r) => { const { pathname } = new URL(r.url()); if (/^\/(api|hubs)\//.test(pathname)) calls.push(pathname) })
  // Stands for a library tab that plays music: this page must leave it alone
  await page.addInitScript(() => {
    const heard: unknown[] = []
    Object.assign(window, { heard })
    new BroadcastChannel('coral.playback').onmessage = (e) => heard.push(e.data)
  })
  await page.goto('/share/token-1')
  await expect(page.getByRole('heading', { name: album.name, level: 1 })).toBeVisible()
  await expect(page).toHaveTitle(`${album.name} by ${album.artists[0].name} · Coral`)
  await expect(page.getByRole('button', { name: 'Download' })).toHaveCount(0)

  // One click plays, and the queue goes on to the next track
  await page.locator('.tracks').getByText(`${album.name} 1`).click()
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await expect(player).toContainText(`${album.name} 2`, { timeout: 15_000 })

  expect(await page.evaluate(() => (window as unknown as { heard: unknown[] }).heard)).toEqual([])
  expect(await page.evaluate(() => localStorage.getItem('coral.playOnTab'))).toBeNull()

  server.disabled.add(server.links[0].id)
  await expect(page.getByText('This shared album is no longer available.')).toBeVisible({ timeout: 15_000 })
  await expect(player).toHaveCount(0)
  expect(calls.filter((c) => !c.startsWith('/api/shared/token-1'))).toEqual([])
})
