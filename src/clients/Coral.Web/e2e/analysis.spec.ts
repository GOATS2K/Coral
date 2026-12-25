import type { Page } from '@playwright/test'
import { fakeLibraryHub, scanProgress } from './fake-library-hub.ts'
import { analysisStatus, expect, real, test } from './mock-api.ts'

// Home's card for the first sound analysis, and the time left in Settings › Sound analysis.

test.beforeEach(() => test.skip(real, 'needs a server in its first analysis'))

const card = (page: Page) => page.locator('.analysis-notice')

test('Home shows the first analysis with the time left', async ({ page, server }) => {
  server.analysis = analysisStatus(6_200, 20_800, { secondsLeft: 9_900 })
  await page.goto('/')
  await expect(card(page)).toContainText('Your music is ready to play.')
  await expect(card(page)).toContainText('Coral is finding music that sounds alike · About 2 h 45 min left')
})

test('an idle Home asks nothing, and a scan that saves tracks brings the card', async ({ page, server }) => {
  await page.clock.install()
  const hub = await fakeLibraryHub(page)
  const reads = server.count(/^\/api\/sound-analysis$/)
  // Every track is analysed: one read on load, then none in the next minute.
  server.analysis = analysisStatus(9, 0, { analysing: false })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect.poll(() => hub.connections).toBe(1)
  await expect.poll(reads).toBe(1)
  await page.clock.runFor(60_000)
  expect(reads()).toBe(1)
  await expect(card(page)).toHaveCount(0)
  // A folder was added: its scan saves tracks, and Home reads the status again.
  // The fake minute without a message ended the hub's connection. It comes back, and Home reads the status once for that.
  await expect.poll(() => hub.connections).toBe(2)
  await expect.poll(reads).toBe(2)
  server.analysis = analysisStatus(110, 490)
  hub.send('LibraryScanProgress', scanProgress(1))
  await expect.poll(reads).toBe(3)
  // Every track is in: the scan card makes room for this one.
  hub.send('LibraryScanProgress', scanProgress(4, true))
  await page.clock.runFor(2_000)
  await expect(card(page)).toContainText('110 of 600')
  // Tracks wait: the 10 s reads run.
  server.analysis = analysisStatus(150, 450)
  await page.clock.runFor(10_000)
  await expect(card(page)).toContainText('150 of 600')
})

test('a new user’s first scan brings the albums and the card to Home', async ({ page, server }) => {
  await page.clock.install()
  const hub = await fakeLibraryHub(page)
  server.empty = true
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Add your music' })).toBeVisible()
  await expect.poll(() => hub.connections).toBe(1)
  // A folder was added on another device: its scan saves the first 50 tracks and analyses them.
  server.empty = false
  server.analysis = analysisStatus(12, 148)
  hub.send('LibraryScanProgress', scanProgress(1))
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  // Every track is in: the scan card makes room for this one, hours before the analysis ends.
  hub.send('LibraryScanProgress', scanProgress(4, true))
  await page.clock.runFor(2_000)
  await expect(card(page)).toContainText('12 of 160')
})

test('saved batches refresh Home at most every 3 s, and the end of indexing refreshes every list once', async ({ page, server }) => {
  await page.clock.install()
  const hub = await fakeLibraryHub(page)
  const recent = server.count(/^\/api\/albums\/recently-added$/)
  const all = server.count(/^\/api\/albums\/all$/)
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect.poll(() => hub.connections).toBe(1)
  expect(recent()).toBe(1)
  hub.send('LibraryScanProgress', scanProgress(1))
  await expect.poll(recent).toBe(2)
  hub.send('LibraryScanProgress', scanProgress(2))
  hub.send('LibraryScanProgress', scanProgress(2))
  await page.clock.runFor(3_000)
  hub.send('LibraryScanProgress', scanProgress(3))
  await expect.poll(recent).toBe(3)
  expect(all()).toBe(1)
  // Every track is saved; the analysis goes on and sends the same again.
  hub.send('LibraryScanProgress', scanProgress(3, true))
  hub.send('LibraryScanProgress', scanProgress(3, true))
  await expect.poll(all).toBe(2)
  await expect.poll(recent).toBe(4)
  await page.clock.runFor(3_000)
  expect(all()).toBe(2)
  expect(recent()).toBe(4)
})

test('Home shows the count until the time is known', async ({ page, server }) => {
  server.analysis = analysisStatus(120, 26_880)
  await page.goto('/')
  await expect(card(page)).toContainText('Coral is finding music that sounds alike · 120 of 27,000')
})

test('a few new tracks and a new folder on a big library show no card', async ({ page, server }) => {
  server.analysis = analysisStatus(27_000, 40)
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
  server.analysis = analysisStatus(27_000, 2_000)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('no card while analysis can’t run', async ({ page, server }) => {
  server.analysis = analysisStatus(0, 27_000, { analysing: false })
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('only admins see it', async ({ page, server }) => {
  server.role = 'User'
  server.analysis = analysisStatus(0, 27_000)
  await page.goto('/')
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('Hide closes it for good', async ({ page, server }) => {
  server.analysis = analysisStatus(0, 27_000)
  await page.goto('/')
  await page.getByRole('button', { name: 'Hide' }).click()
  await expect(card(page)).toHaveCount(0)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('once shown it stays past the halfway point, and goes when the run ends', async ({ page, server }) => {
  server.analysis = analysisStatus(100, 26_900)
  await page.goto('/')
  await expect(card(page)).toBeVisible()
  server.analysis = analysisStatus(20_000, 7_000)
  await page.reload()
  await expect(card(page)).toContainText('20,000 of 27,000')
  server.analysis = analysisStatus(27_000, 0)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
  // The run ended, so the next one past its halfway point starts from the first rule.
  server.analysis = analysisStatus(20_000, 7_000)
  await page.reload()
  await expect(page.getByRole('heading', { name: 'Recently added' })).toBeVisible()
  await expect(card(page)).toHaveCount(0)
})

test('it stays through a short pause and goes after a minute of it', async ({ page, server }) => {
  await page.clock.install()
  server.analysis = analysisStatus(100, 26_900)
  await page.goto('/')
  await expect(card(page)).toBeVisible()
  server.analysis = analysisStatus(150, 26_850, { analysing: false })
  await page.clock.fastForward(11_000)
  await expect(card(page)).toContainText('150 of 27,000')
  await page.clock.fastForward(61_000)
  await expect(card(page)).toHaveCount(0)
  server.analysis = analysisStatus(200, 26_800)
  await page.clock.fastForward(11_000)
  await expect(card(page)).toContainText('200 of 27,000')
})

test('Settings shows the time left once it is known', async ({ page, server }) => {
  server.analysis = analysisStatus(6_200, 20_800)
  await page.goto('/settings/sound-analysis')
  await expect(page.getByText('6,200 of 27,000')).toBeVisible()
  await expect(page.getByText(/left$/)).toHaveCount(0)
  server.analysis = analysisStatus(6_200, 20_800, { secondsLeft: 9_900 })
  await page.reload()
  await expect(page.getByText('About 2 h 45 min left')).toBeVisible()
})
