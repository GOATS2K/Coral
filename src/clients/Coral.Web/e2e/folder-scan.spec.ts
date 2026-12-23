import { expect, real, scanOf, test } from './mock-api.ts'
import type { MockServer } from './mock-api.ts'

// Each state of a folder's scan, as its row in Settings › Music folders and the setup step shows it.
test.skip(real, 'sets the folders’ scans itself')

const id = '00000000-0000-4000-8000-0000000000f1'
const base = { id, path: '/music', trackCount: 0, lastScan: '0001-01-01T00:00:00', scanHeld: false }

/** The folder's scan moves on: the page shows it at its next refresh (every 2 s while a folder scans). */
const set = (server: MockServer, folder: Partial<MockServer['folders'][number]>) => { server.folders = [{ ...base, ...folder }] }

const states: [string, Partial<MockServer['folders'][number]>][] = [
  ['Waiting to scan', { pendingScan: scanOf(id, { phase: 'Waiting' }) }],
  ['Waiting to scan', { scanHeld: true }],
  ['Scanning', { pendingScan: scanOf(id, { phase: 'Listing' }) }],
  ['Scanning · 12,400 files found', { pendingScan: scanOf(id, { phase: 'Listing', filesFound: 12_400 }) }],
  ['Scanning · 3,240 of 8,300', { scan: scanOf(id, { phase: 'Reading', expectedTracks: 8_300, tracksAdded: 3_200, tracksUpdated: 40 }) }],
  ['8,300 tracks', { trackCount: 8_300 }],
]

test('a folder’s row follows its scan from the add to the end', async ({ page, server }) => {
  await page.goto('/settings/folders')
  await page.getByRole('textbox', { name: 'Folder path' }).fill('/music')
  await page.getByRole('button', { name: 'Add' }).click()
  const row = page.locator('.set-row', { hasText: '/music' })
  // Right after the add, before the server has started the scan
  await expect(row).toContainText('Waiting to scan')
  await expect(row).not.toContainText('0 tracks')
  for (const [text, folder] of states.slice(2)) {
    set(server, { ...folder, id: server.folders[0].id })
    await expect(row).toContainText(text)
  }
})

test('the setup step shows each state of the scan', async ({ page, server }) => {
  server.setup = true
  set(server, states[0][1])
  await page.goto('/')
  await page.getByRole('textbox', { name: 'Username' }).fill('admin')
  await page.getByRole('textbox', { name: 'Password' }).fill('secret')
  await page.getByRole('button', { name: 'Continue' }).click()
  const row = page.locator('.auth-row.folder', { hasText: '/music' })
  for (const [text, folder] of states) {
    set(server, folder)
    await expect(row).toContainText(text)
  }
})

test('an older server’s scan still reads Scanning', async ({ page, server }) => {
  // No phase, no pendingScan, no scanHeld: what servers before these fields answer
  const old = scanOf(id, { expectedTracks: 0 }) as Partial<ReturnType<typeof scanOf>>
  delete old.phase
  delete old.filesFound
  delete old.trigger
  server.folders = [{ id, path: '/music', trackCount: 0, lastScan: '0001-01-01T00:00:00', scan: old } as MockServer['folders'][number]]
  await page.goto('/settings/folders')
  const row = page.locator('.set-row', { hasText: '/music' })
  await expect(row).toContainText('Scanning')
  server.folders = [{ ...server.folders[0], scan: { ...old, expectedTracks: 120, tracksAdded: 20 } as ReturnType<typeof scanOf> }]
  await expect(row).toContainText('Scanning · 20 of 120')
})
