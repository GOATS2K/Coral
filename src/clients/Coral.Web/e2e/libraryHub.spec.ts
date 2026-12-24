import { createServer, type ViteDevServer } from 'vite'
import { fakeLibraryHub } from './fake-library-hub.ts'
import { albums, expect, real, test } from './mock-api.ts'

// /hubs/library: the one connection keeps trying until the server answers, and after it was down the library
// refreshes once. A fake hub (routeWebSocket) and a fake clock (page.clock): no real server, no sleeps.

const artistId = albums[0].artists[0].id
const artistApi = new RegExp(`^/api/artists/${artistId}$`)

test.beforeEach(() => test.skip(real, 'a fake hub'))

test('the first start fails, a later one works, then a finished scan refreshes the page', async ({ page, server }) => {
  await page.clock.install()
  const hub = await fakeLibraryHub(page)
  hub.down = true
  const artistRequests = server.count(artistApi)
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
  await expect.poll(() => hub.failed).toBeGreaterThan(0)
  expect(artistRequests()).toBe(1)

  // The server is back: the next try (after 1 s) connects, and a scan that finished meanwhile is not missed.
  hub.down = false
  await page.clock.runFor(1000)
  await expect.poll(() => hub.connections).toBe(1)
  await expect.poll(() => artistRequests()).toBe(2)

  hub.send('LibraryScanComplete')
  await expect.poll(() => artistRequests()).toBe(3)
})

test('a connection that comes back refreshes the library once', async ({ page, server }) => {
  await page.clock.install()
  const hub = await fakeLibraryHub(page)
  const artistRequests = server.count(artistApi)
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
  await expect.poll(() => hub.connections).toBe(1)
  expect(artistRequests()).toBe(1)

  // Down for longer than the default policy's last try (30 s): this one keeps trying, every 30 s at most.
  hub.down = true
  await hub.drop()
  await page.clock.runFor(60_000)
  await expect.poll(() => hub.failed).toBeGreaterThan(2)
  expect(artistRequests()).toBe(1)

  hub.down = false
  await page.clock.runFor(30_000)
  await expect.poll(() => hub.connections).toBe(2)
  await expect.poll(() => artistRequests()).toBe(2)
  // One refresh for the reconnect: the next request is the scan's.
  hub.send('LibraryScanComplete')
  await expect.poll(() => artistRequests()).toBe(3)
})

// A hot update from Vite's dev server, on a server of this test's own (as playOn.spec.ts does): the page loads again,
// so the old connection, its retry and the old cache are gone with the old page.
test.describe('hot update', () => {
  let vite: ViteDevServer
  test.beforeAll(async () => {
    process.env.CORAL_API = 'http://127.0.0.1:9'
    vite = await createServer({ server: { port: 0, host: '127.0.0.1', watch: null }, logLevel: 'silent' })
    await vite.listen()
  })
  test.afterAll(async () => { await vite?.close() })

  for (const file of ['/src/lib/libraryHub.ts', '/src/api/queries.ts']) {
    test(`a hot update of ${file} loads the page again`, async ({ page, isMobile }) => {
      test.skip(isMobile, 'one page is enough for the dev server')
      await page.goto(`${vite.resolvedUrls?.local[0]}albums`)
      await expect(page.locator('.cards .card').first()).toBeVisible()
      await page.evaluate(() => { (window as unknown as { before: boolean }).before = true })
      const mod = await vite.moduleGraph.getModuleByUrl(file)
      if (!mod) throw new Error(`${file} is not loaded`)
      await vite.reloadModule(mod)
      // The page may be mid-reload when asked: ask again.
      await expect.poll(() => page.evaluate(() => 'before' in window).catch(() => true)).toBe(false)
    })
  }
})
