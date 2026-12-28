import type { Locator, Page } from '@playwright/test'
import { albums, expect, real, test, type MockServer } from './mock-api.ts'

// Track details' File section: the format from the track, the size, audio MD5, filename and folder from file-info.
// Low Tide 1 is a FLAC file here, 2 an MP3 and 3 an AAC file.

const lowTide = albums[0]
const folder = '/music/Tidal Lines - Low Tide (2021) [WEB]'
const flacName = '01 - Tidal Lines - Low Tide 1.flac'
const md5 = '6EB5A6A61A7B57189FDC0D287554E09F'
const formats = [
  { codec: 'flac', sampleRate: 22050, bitDepth: 16, bitrate: 935, channels: 2 },
  { codec: 'mp3', sampleRate: 44100, bitrate: 320, channels: 2 },
  { codec: 'aac', sampleRate: 44100, bitrate: 158, channels: 1 },
]
const labels = (dialog: Locator) => section(dialog).locator('dt')
/** The list under the File label. */
const section = (dialog: Locator) => dialog.locator('h3:text-is("File") + dl')
const value = (dialog: Locator, label: string) => section(dialog).locator('.td-row').filter({ has: dialog.page().locator(`dt:text-is("${label}")`) }).locator('dd')

test.beforeEach(async ({ page, server }) => {
  test.skip(real, 'the fake library has the files')
  await page.route((u) => u.pathname === `/api/albums/${lowTide.id}`, (r) => r.fulfill({
    json: { ...lowTide, tracks: lowTide.tracks.map((t, i) => ({ ...t, format: formats[i] })) },
  }))
  const files = [
    { fileName: flacName, sizeInBytes: 31_617_299, audioMd5: md5, folder },
    { fileName: '02 - Tidal Lines - Low Tide 2.mp3', sizeInBytes: 13_784_268, audioMd5: null, folder },
    { fileName: '03 - Tidal Lines - Low Tide 3.m4a', sizeInBytes: 7_010_581, audioMd5: null, folder },
  ]
  files.forEach((f, i) => server.files.set(lowTide.tracks[i].id, f))
})

async function details(page: Page, n: number, isMobile: boolean) {
  await page.goto(`/albums/${lowTide.id}`)
  return open(page, n, isMobile)
}

async function open(page: Page, n: number, isMobile: boolean) {
  const row = page.getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
  const item = page.getByRole('menuitem', { name: 'Track details' })
  // Again when the scroll into view closed the menu (see key-bpm.spec.ts).
  await expect(async () => {
    if (!await item.isVisible()) {
      if (isMobile) await row.getByRole('button', { name: `More options for Low Tide ${n}` }).click()
      else await row.click({ button: 'right' })
    }
    await item.click({ timeout: 1000 })
  }).toPass()
  const dialog = page.getByRole('dialog', { name: 'Track details' })
  await expect(dialog).toBeVisible()
  return dialog
}

const rename = (server: MockServer, fileName: string) =>
  server.files.set(lowTide.tracks[0].id, { fileName, sizeInBytes: 1_000_000, audioMd5: md5, folder })
const lines = (l: Locator) => l.evaluate((e) => Math.round(e.getBoundingClientRect().height / parseFloat(getComputedStyle(e).lineHeight)))
/** Something inside is wider than its box. Lines cut with "…" don't count. */
const sideways = (l: Locator) => l.evaluate((e) => [e, ...Array.from(e.querySelectorAll<HTMLElement>(':not(.ell)'))]
  .some((x) => getComputedStyle(x).overflowX !== 'visible' && x.scrollWidth > x.clientWidth + 1))

test('an admin sees a FLAC file with its MD5 and folder', async ({ page, isMobile }) => {
  const dialog = await details(page, 1, isMobile)
  await expect(labels(dialog)).toHaveText(['Format', 'Bitrate', 'Sample rate', 'Bit depth', 'Channels', 'Size', 'Audio MD5', 'Filename', 'Folder'])
  await expect(section(dialog).locator('dd')).toHaveText(['FLAC · Lossless', '935 kbps', '22.05kHz', '16-bit', 'Stereo', '32 MB', md5, flacName, folder])
})

test('MP3 and AAC files are lossy and have no bit depth or MD5', async ({ page, isMobile }) => {
  const mp3 = await details(page, 2, isMobile)
  await expect(section(mp3).locator('dd')).toHaveText(['MP3 · Lossy', '320 kbps', '44.1kHz', 'Stereo', '14 MB', '02 - Tidal Lines - Low Tide 2.mp3', folder])
  const aac = await details(page, 3, isMobile)
  await expect(section(aac).locator('dd')).toHaveText(['AAC · Lossy', '158 kbps', '44.1kHz', 'Mono', '7 MB', '03 - Tidal Lines - Low Tide 3.m4a', folder])
  await expect(labels(aac)).toHaveText(['Format', 'Bitrate', 'Sample rate', 'Channels', 'Size', 'Filename', 'Folder'])
})

test('a user who is not an admin sees no folder', async ({ page, server, isMobile }) => {
  server.role = 'User'
  const dialog = await details(page, 1, isMobile)
  await expect(value(dialog, 'Filename')).toHaveText(flacName)
  await expect(value(dialog, 'Audio MD5')).toHaveText(md5)
  await expect(labels(dialog)).not.toContainText(['Folder'])
  await expect(dialog).not.toContainText('/music')
})

test('the format shows before the server answers, and when it fails', async ({ page, server, isMobile }) => {
  const held = server.hold(/\/file-info$/)
  const waiting = await details(page, 1, isMobile)
  await expect.poll(held.requests).toBe(1)
  await expect(labels(waiting)).toHaveText(['Format', 'Bitrate', 'Sample rate', 'Bit depth', 'Channels'])
  held.release()
  await expect(value(waiting, 'Size')).toHaveText('32 MB')

  const count = server.count(/\/file-info$/)
  server.fail(/\/file-info$/, 500, 100)
  const failed = await details(page, 1, isMobile)
  await expect.poll(count).toBe(1)
  await expect(labels(failed)).toHaveText(['Format', 'Bitrate', 'Sample rate', 'Bit depth', 'Channels'])
})

test('saving tags refreshes the file', async ({ page, server, isMobile }) => {
  const dialog = await details(page, 1, isMobile)
  await expect(value(dialog, 'Size')).toHaveText('32 MB')
  await page.keyboard.press('Escape')
  // What the tag editor does after a save (savedToast): the file on disk is another size now.
  server.files.set(lowTide.tracks[0].id, { fileName: flacName, sizeInBytes: 35_000_000, audioMd5: md5, folder })
  await page.evaluate(() => import('/src/api/queries.ts').then((m: { invalidateLibrary: () => Promise<unknown> }) => m.invalidateLibrary()))
  await open(page, 1, isMobile)
  await expect(value(dialog, 'Size')).toHaveText('35 MB')
})

test('lists ask for no file', async ({ page, server }) => {
  const asked = server.count(/\/file-info$/)
  await page.goto(`/albums/${lowTide.id}`)
  await expect(page.getByRole('listitem', { name: 'Low Tide 3', exact: true })).toBeVisible()
  await page.goto('/tracks')
  await expect(page.getByRole('listitem').first()).toBeVisible()
  expect(asked()).toBe(0)
})

test('a 96-character filename is on one line on a big screen and wraps on a phone', async ({ page, server, isMobile }) => {
  // The longest name in the test library.
  const name = '10 - MF DOOM - Who You Think I Am& (feat. K.D., King Ghidra, Kong, MNegalon, Rodan & X-Ray).flac'
  rename(server, name)
  const dialog = await details(page, 1, isMobile)
  await expect(value(dialog, 'Filename')).toHaveText(name)
  await page.evaluate(() => document.fonts.ready)
  if (isMobile) expect(await lines(value(dialog, 'Filename'))).toBeGreaterThan(1)
  else expect(await lines(value(dialog, 'Filename'))).toBe(1)
  expect(await sideways(dialog)).toBe(false)
})

test('a 255-character filename with no spaces shows in full', async ({ page, server, isMobile }) => {
  const name = `${'Low_Tide_'.repeat(28).slice(0, 250)}.flac`
  expect(name).toHaveLength(255)
  rename(server, name)
  const dialog = await details(page, 1, isMobile)
  await expect(value(dialog, 'Filename')).toHaveText(name)
  expect(await lines(value(dialog, 'Filename'))).toBeGreaterThan(1)
  expect(await sideways(dialog)).toBe(false)
})

test('the lists scroll with the wheel and the keyboard, and the X stays', { tag: '@firefox' }, async ({ page, isMobile }) => {
  await page.setViewportSize({ width: isMobile ? 390 : 1280, height: 600 })
  const dialog = await details(page, 1, isMobile)
  const last = value(dialog, 'Folder')
  await expect(last).not.toBeInViewport()
  const close = dialog.getByRole('button', { name: 'Close' })
  await expect(close).toBeFocused()

  await page.keyboard.press('Tab')
  await page.keyboard.press('End')
  await expect(last).toBeInViewport({ ratio: 1 })
  await expect(close).toBeInViewport({ ratio: 1 })
  // Again when the key came while End still scrolled: the phone's smooth scroll drops it.
  await expect(async () => {
    await page.keyboard.press('Home')
    await expect(last).not.toBeInViewport({ timeout: 1000 })
  }).toPass({ timeout: 10_000 })

  if (!isMobile) {
    await dialog.getByText('Mood', { exact: true }).hover()
    await page.mouse.wheel(0, 2000)
    await expect(last).toBeInViewport({ ratio: 1 })
    await expect(close).toBeInViewport({ ratio: 1 })
  }
  await close.click()
  await expect(dialog).toBeHidden()
})

test('the dialog is in the middle of the window', async ({ page, isMobile }) => {
  const dialog = await details(page, 1, isMobile)
  await expect(value(dialog, 'Size')).toBeVisible()
  const { above, below } = await dialog.evaluate((e) => {
    const box = e.getBoundingClientRect()
    return { above: box.top, below: innerHeight - box.bottom }
  })
  expect(above).toBeGreaterThanOrEqual(16)
  expect(Math.abs(above - below)).toBeLessThanOrEqual(1)
})
