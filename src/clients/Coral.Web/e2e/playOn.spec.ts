import type { Page, WebSocketRoute } from '@playwright/test'
import { createServer, type ViteDevServer } from 'vite'
import type { components } from '../src/api/schema.d.ts'
import { albums, expect, real, test } from './mock-api.ts'

// Play on while another device plays: this page mirrors it, and only the mirror's clock moves the position.
// A fake hub (routeWebSocket) and a fake clock (page.clock): no real server, no sleeps.

type S = components['schemas']
const me = '00000000-0000-4000-8000-0000000000d1'
const desktop = '00000000-0000-4000-8000-0000000000d2'
const track = { ...albums[0].tracks[0], durationInSeconds: 300 }
const queue: S['PlaybackQueueDto'] = {
  queueRevision: 1,
  items: [{ itemId: '00000000-0000-4000-8000-0000000000f1', trackId: track.id, auto: false, playlistId: null, track }],
}
const devices: S['PlaybackDeviceDto'][] = [
  { id: desktop, name: 'Studio', kind: 'Desktop', isOnline: true, isActive: true, canPlay: true, supportsVolume: false },
  { id: me, name: 'Browser', kind: 'Web', isOnline: true, isActive: false, canPlay: true, supportsVolume: false },
]
// serverTime equals updatedAt: the page counts from when the state arrives, so the fake clock needs no sync.
const at = '2026-12-16T12:00:00Z'
const playing = (revision: number, positionMs: number): S['PlaybackStateDto'] => ({
  revision, activeDeviceId: desktop, queueRevision: 1, currentItemId: queue.items[0].itemId, isPlaying: true, positionMs,
  updatedAt: at, serverTime: at, shuffle: false, repeat: 'Off', autoplay: false, volume: null,
})

const rs = '\x1e'
type HubMessage = { type: number; invocationId?: string; target?: string }

/** /hubs/playback: every Register answers with `snapshot()`; the test pushes with `send`. */
async function fakeHub(page: Page, snapshot: (n: number) => S['PlaybackStateDto']) {
  const hub = { registrations: 0, registeredAt: 0, socket: null as WebSocketRoute | null }
  await page.route((u) => u.pathname === '/api/Devices', (r) => r.fulfill({
    json: [{ id: me, name: 'Browser', type: 'Web', os: 'Linux', lastSeenAt: at, hasActiveSession: true, isCurrent: true }],
  }))
  await page.route((u) => u.pathname === '/hubs/playback/negotiate', (r) => r.fulfill({
    json: { negotiateVersion: 1, connectionId: 'c', connectionToken: 't', availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text'] }] },
  }))
  await page.routeWebSocket((u) => u.pathname === '/hubs/playback', (ws) => {
    hub.socket = ws
    ws.onMessage((data) => {
      for (const part of String(data).split(rs).filter(Boolean)) {
        const m = JSON.parse(part) as HubMessage & { protocol?: string }
        if (m.protocol) { ws.send(`{}${rs}`); continue }
        if (m.type !== 1 || !m.invocationId) continue
        const result = m.target === 'Register' ? { devices, queue, state: snapshot(++hub.registrations) } : null
        if (result) hub.registeredAt = Date.now()
        ws.send(JSON.stringify({ type: 3, invocationId: m.invocationId, result }) + rs)
      }
    })
  })
  return {
    get registrations() { return hub.registrations },
    /** When the last Register was answered (the test's clock). */
    get registeredAt() { return hub.registeredAt },
    send: (target: string, arg: unknown) => hub.socket?.send(JSON.stringify({ type: 1, target, arguments: [arg] }) + rs),
  }
}

/**
 * Records every write to positionAtom, from the page's own modules. The store comes from the jotai URL Vite gave
 * atoms.ts, so it's the app's store.
 */
async function watchPosition(page: Page) {
  await page.evaluate(async () => {
    const w = window as unknown as { seen?: number[] }
    if (w.seen) return
    const src = await (await fetch('/src/state/atoms.ts')).text()
    const jotai = src.match(/from "([^"]*\/jotai\.js[^"]*)"/)?.[1]
    if (!jotai) throw new Error('no jotai import in atoms.ts')
    const { getDefaultStore } = await import(/* @vite-ignore */ jotai) as typeof import('jotai')
    const { positionAtom } = await import(/* @vite-ignore */ '/src/state/atoms.ts') as typeof import('../src/state/atoms.ts')
    const store = getDefaultStore()
    const seen: number[] = [store.get(positionAtom)]
    w.seen = seen
    store.sub(positionAtom, () => { (w.seen ?? seen).push(store.get(positionAtom)) })
  })
}
const seen = (page: Page) => page.evaluate(() => (window as unknown as { seen: number[] }).seen)
const reset = (page: Page) => page.evaluate(() => { const w = window as unknown as { seen: number[] }; w.seen = w.seen.slice(-1) })

/**
 * One clock writes the position: each value is the last one or later, and it moves by about the time that passed
 * (the fake clock also runs at its own pace between steps).
 */
function oneWriter(values: number[], from: number, ms: number) {
  expect(values[0], 'the position before').toBeCloseTo(from, 0)
  for (let i = 1; i < values.length; i++) expect(values[i], `write ${i} of ${values.join(', ')}`).toBeGreaterThanOrEqual(values[i - 1])
  expect(values.at(-1), `the last of ${values.join(', ')}`).toBeLessThanOrEqual(values[0] + ms / 1000 + 0.5)
}

/** Where the mirrored position should be now: `seconds` in when the hub answered, plus the time since. */
const now = (hub: { registeredAt: number }, seconds: number) => seconds + (Date.now() - hub.registeredAt) / 1000

/**
 * The page mirrors the state the hub sent last, `seconds` in: the position is that plus the time since the hub
 * answered (the clock runs between steps). A page that loads slowly can't miss it.
 */
const mirrored = async (page: Page, hub: { registeredAt: number }, seconds: number) => {
  await watchPosition(page)
  await expect.poll(async () => {
    const last = (await seen(page)).at(-1) ?? -1
    return Math.round(last - now(hub, 0))
  }).toBe(seconds)
}
const hubModule = '/src/remote/hub.ts'

test.beforeEach(() => test.skip(real, 'a fake hub'))

test('the position has one writer after the hub stops and starts', async ({ page }) => {
  await page.clock.install()
  const hub = await fakeHub(page, (n) => playing(n, n === 1 ? 30_000 : 100_000))
  await page.goto('/albums')
  await mirrored(page, hub, 30)
  await page.clock.runFor(1000)

  await reset(page)
  await page.evaluate((m) => import(/* @vite-ignore */ m).then((h: typeof import('../src/remote/hub.ts')) => h.stopHub()), hubModule)
  await page.clock.runFor(2000)
  expect(new Set(await seen(page)).size, 'writes after stopHub').toBe(1)

  // Signed in again: the other device seeked to 1:40 meanwhile.
  await page.evaluate((m) => import(/* @vite-ignore */ m).then((h: typeof import('../src/remote/hub.ts')) => h.startHub()), hubModule)
  await expect.poll(() => hub.registrations).toBe(2)
  await mirrored(page, hub, 100)
  await reset(page)
  const from = now(hub, 100)
  await page.clock.runFor(2000)
  oneWriter(await seen(page), from, 2000)
})

test('taking over here stops the mirror’s clock', async ({ page }) => {
  await page.clock.install()
  const hub = await fakeHub(page, () => playing(1, 30_000))
  await page.goto('/albums')
  await mirrored(page, hub, 30)
  await reset(page)
  // Picked up paused at 0:02: only the audio element moves the position now, and it doesn't play.
  hub.send('TakeOver', { state: { ...playing(2, 2000), isPlaying: false }, queue, play: false, transferId: '00000000-0000-4000-8000-0000000000e9' })
  await expect.poll(async () => Math.round((await seen(page)).at(-1) ?? -1)).toBe(2)
  await page.clock.runFor(2000)
  expect(Math.max(...(await seen(page)).slice(1)), `writes ${(await seen(page)).join(', ')}`).toBeLessThan(3)
})

// A hot update of hub.ts from Vite's dev server, on a server of this test's own (reloadModule, as if the file
// changed), so the other tests' pages don't see it.
test.describe('hot update', () => {
  let vite: ViteDevServer
  test.beforeAll(async () => {
    // As playwright.config.ts does for its own server: the proxy points at a closed port, so no request reaches a real one.
    process.env.CORAL_API = 'http://127.0.0.1:9'
    vite = await createServer({ server: { port: 0, host: '127.0.0.1', watch: null }, logLevel: 'silent' })
    await vite.listen()
  })
  test.afterAll(async () => { await vite?.close() })

  test('the position has one writer after a hot update of hub.ts', async ({ page, isMobile }) => {
    test.skip(isMobile, 'one page is enough for the dev server')
    await page.clock.install()
    const hub = await fakeHub(page, (n) => playing(n, n === 1 ? 30_000 : 100_000))
    await page.goto(`${vite.resolvedUrls?.local[0]}albums`)
    await mirrored(page, hub, 30)
    await page.clock.runFor(1000)

    const mod = await vite.moduleGraph.getModuleByUrl(hubModule)
    if (!mod) throw new Error(`${hubModule} is not loaded`)
    await vite.reloadModule(mod)
    await expect.poll(() => hub.registrations).toBe(2)
    await mirrored(page, hub, 100)
    await reset(page)
    const from = now(hub, 100)
    await page.clock.runFor(2000)
    oneWriter(await seen(page), from, 2000)
  })

  test('a hot update of engine.ts loads the page again', async ({ page, isMobile }) => {
    test.skip(isMobile, 'one page is enough for the dev server')
    await page.goto(`${vite.resolvedUrls?.local[0]}albums`)
    await expect(page.locator('.cards .card').first()).toBeVisible()
    await page.evaluate(() => { (window as unknown as { before: boolean }).before = true })
    const mod = await vite.moduleGraph.getModuleByUrl('/src/player/engine.ts')
    if (!mod) throw new Error('engine.ts is not loaded')
    await vite.reloadModule(mod)
    // A new page: the old audio element is gone with the old one.
    await expect.poll(() => page.evaluate(() => 'before' in window)).toBe(false)
  })
})
