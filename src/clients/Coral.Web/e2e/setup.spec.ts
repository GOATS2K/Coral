import { expect, real, test } from './mock-api.ts'

// First run has no offline card: when a scan's polling can't reach the server, the Add your music step shows Can't reach.
test.skip(real, 'needs a server that asks for setup')

test('first run shows Can’t reach when the server goes away during a scan', async ({ page, server }) => {
  server.setup = true
  server.folders = [{
    id: '00000000-0000-4000-8000-0000000000f1', path: '/music', trackCount: 3, lastScan: '2026-12-10T12:00:00Z',
    scan: {
      requestId: '00000000-0000-4000-8000-0000000000f2', libraryId: '00000000-0000-4000-8000-0000000000f1', libraryName: 'music',
      expectedTracks: 10, tracksAdded: 3, tracksUpdated: 0, tracksDeleted: 0, tracksSkipped: 0, embeddingsCompleted: 0,
      startedAt: '2026-12-10T12:00:00Z', completedAt: null, isFailed: false,
    },
  }]
  await page.goto('/')
  await page.getByRole('textbox', { name: 'Username' }).fill('admin')
  await page.getByRole('textbox', { name: 'Password' }).fill('secret')
  await page.getByRole('button', { name: 'Continue' }).click()
  await expect(page.getByText('/music')).toBeVisible()

  // The scan's polling now gets the proxy's 502: the folders have data, and the step still says it can't reach Coral.
  server.fail(/^\/api\/music-folders$/, 502, Infinity)
  await expect(page.getByRole('heading', { name: 'Can’t reach Coral' })).toBeVisible()
})
