import type { Page } from '@playwright/test'
import { fakeLibraryHub, scan } from './fake-library-hub.ts'
import { analysisStatus, expect, real, scanOf, test } from './mock-api.ts'

// Home's scan card: from the first news of a scan until all its tracks are in.
test.skip(real, 'sends the scans itself')

const card = (page: Page) => page.locator('.scan-card')
const recent = (page: Page) => page.getByRole('heading', { name: 'Recently added' })
const progress = 'LibraryScanProgress'
const id = '00000000-0000-4000-8000-0000000000f1'
const folder = { id, path: '/music', trackCount: 300, lastScan: '2026-12-10T12:00:00Z', albumsWithoutName: 'FolderName' as const, scanHeld: false }

test('an empty library, then the first albums, then all tracks are in', async ({ page, server }) => {
  const hub = await fakeLibraryHub(page)
  server.empty = true
  await page.goto('/')
  await expect(page.locator('.no-music')).toBeVisible()
  await expect.poll(() => hub.connections).toBe(1)
  hub.send(progress, scan(1))
  await expect(card(page)).toHaveText('Scanning')
  await expect(page.locator('.no-music')).toHaveCount(0)
  hub.send(progress, scan(1, { filesFound: 12_400 }))
  await expect(card(page)).toHaveText('Scanning · 12,400 files found')
  server.empty = false
  const reading = { counted: true, phase: 'Reading', filesFound: 8300, expectedTracks: 8300, tracksAdded: 3200, tracksUpdated: 40, batchesSaved: 1 }
  hub.send(progress, scan(1, reading))
  await expect(card(page)).toHaveText('Scanning · 3,240 of 8,300 tracks')
  await expect(recent(page)).toBeVisible()
  await expect(card(page)).toBeVisible()
  hub.send(progress, scan(1, { ...reading, tracksAdded: 8260, indexingDone: true, phase: 'Analysing' }))
  await expect(card(page)).toHaveCount(0)
  await expect(recent(page)).toBeVisible()
})

test('two folders are added up, for a user who is no admin too', async ({ page, server }) => {
  server.role = 'User'
  const hub = await fakeLibraryHub(page)
  const reading = { counted: true, phase: 'Reading', filesFound: 100, expectedTracks: 100 }
  hub.running = [scan(1, { ...reading, tracksAdded: 90 }), scan(2, { phase: 'Waiting' })]
  await page.goto('/')
  await expect(card(page)).toHaveText('Scanning · 90 of 100 tracks')
  hub.send('LibraryScanComplete', scan(1))
  hub.send(progress, scan(2, { ...reading, expectedTracks: 200, tracksAdded: 10 }))
  await expect(card(page)).toHaveText('Scanning · 100 of 300 tracks')
  // Another page and back: the card is still there
  await page.getByRole('link', { name: 'Albums' }).first().click()
  await expect(card(page)).toHaveCount(0)
  await page.goBack()
  await expect(card(page)).toBeVisible()
  hub.send('LibraryScanFailed', scan(1))
  hub.send('LibraryScanFailed', scan(2))
  await expect(card(page)).toHaveCount(0)
})

test('a rescan with nothing new and the file watcher show no card', async ({ page }) => {
  const hub = await fakeLibraryHub(page)
  await page.goto('/')
  await expect.poll(() => hub.connections).toBe(1)
  hub.send(progress, scan(1, { trigger: 'Manual' }))
  hub.send(progress, scan(1, { trigger: 'Manual', counted: true, phase: 'Reading' }))
  hub.send(progress, scan(2, { trigger: 'FileSystemEvent', fromFileWatcher: true, counted: true, phase: 'Reading', expectedTracks: 3, filesFound: 3 }))
  // The last one shows, so the ones before were read
  hub.send(progress, scan(3, { trigger: 'Manual', filesFound: 7 }))
  await expect(card(page)).toHaveText('Scanning · 7 files found')
  hub.send('LibraryScanComplete', scan(3))
  await expect(card(page)).toHaveCount(0)
})

test('a second folder held for the GPU answer reads Waiting to scan, for admins', async ({ page, server }) => {
  server.folders = [folder, { ...folder, id: id.replace(/1$/, '2'), path: '/srv', trackCount: 0, scanHeld: true }]
  await page.goto('/')
  await expect(recent(page)).toBeVisible()
  await expect(card(page)).toHaveText('Waiting to scan')
  // The answer was given: the next read has no held scan
  server.folders = [folder]
  await expect(card(page)).toHaveCount(0)
  server.folders = [{ ...folder, pendingScan: scanOf(id, { phase: 'Listing', filesFound: 40 }) }]
  await page.reload()
  await expect(card(page)).toHaveText('Scanning · 40 files found')
})

test('only the scan card shows while tracks are scanned and analysed, then the analysis card', async ({ page, server }) => {
  const hub = await fakeLibraryHub(page)
  hub.running = [scan(1, { counted: true, phase: 'Reading', expectedTracks: 160, tracksAdded: 50 })]
  server.analysis = analysisStatus(12, 148)
  const read = page.waitForResponse('**/api/sound-analysis')
  await page.goto('/')
  await read
  await expect(card(page)).toHaveText('Scanning · 50 of 160 tracks')
  await expect(page.locator('.analysis-notice')).toHaveCount(0)
  hub.send(progress, scan(1, { counted: true, phase: 'Analysing', indexingDone: true, expectedTracks: 160, tracksAdded: 160 }))
  await expect(page.locator('.analysis-notice')).toContainText('12 of 160')
  await expect(card(page)).toHaveCount(0)
})
