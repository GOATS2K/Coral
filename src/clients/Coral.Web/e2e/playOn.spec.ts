import type { Page, WebSocketRoute } from '@playwright/test'
import { createServer, type ViteDevServer } from 'vite'
import type { components } from '../src/api/schema.d.ts'
import { albums, expect, playlistId, real, test } from './mock-api.ts'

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
type HubMessage = { type: number; invocationId?: string; target?: string; arguments?: unknown[] }

/** /hubs/playback: every Register answers with `snapshot()`; the test pushes with `send`, and reads what the page sent in `invoked`. */
/** `refuse`: the error the hub answers each Command with, as the server's HubException does (NoActivePlayer). */
async function fakeHub(page: Page, snapshot: (n: number) => S['PlaybackStateDto'], deviceList = devices, refuse?: string, mirrored = queue) {
  const hub = { registrations: 0, registeredAt: 0, socket: null as WebSocketRoute | null, invoked: [] as { target: string; args: unknown[] }[] }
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
        hub.invoked.push({ target: m.target ?? '', args: m.arguments ?? [] })
        const result = m.target === 'Register' ? { devices: deviceList, queue: mirrored, state: snapshot(++hub.registrations) } : null
        if (result) hub.registeredAt = Date.now()
        if (refuse && m.target === 'Command') {
          ws.send(JSON.stringify({ type: 3, invocationId: m.invocationId, error: `An unexpected error occurred invoking 'Command' on the server. HubException: ${refuse}` }) + rs)
          continue
        }
        ws.send(JSON.stringify({ type: 3, invocationId: m.invocationId, result }) + rs)
      }
    })
  })
  return {
    get registrations() { return hub.registrations },
    /** The volumes the page sent with SetVolume commands. */
    get volumesSent() {
      return hub.invoked.filter((i) => i.target === 'Command').map((i) => i.args[0] as S['PlaybackCommandDto'])
        .filter((c) => c.kind === 'SetVolume').map((c) => c.volume)
    },
    /** What the page sent, in order. */
    get invoked() { return hub.invoked },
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

/** The volume the page's sliders show (volumeAtom), read from the app's own store. */
const shownVolume = (page: Page) => page.evaluate(async () => {
  const src = await (await fetch('/src/state/atoms.ts')).text()
  const jotai = src.match(/from "([^"]*\/jotai\.js[^"]*)"/)?.[1]
  if (!jotai) throw new Error('no jotai import in atoms.ts')
  const { getDefaultStore } = await import(/* @vite-ignore */ jotai) as typeof import('jotai')
  const { volumeAtom } = await import(/* @vite-ignore */ '/src/state/atoms.ts') as typeof import('../src/state/atoms.ts')
  return getDefaultStore().get(volumeAtom)
})
/** Moves this page's volume slider, as a drag or a key does. */
const setVolume = (page: Page, v: number) => page.evaluate(([v]) =>
  import(/* @vite-ignore */ '/src/player/engine.ts').then((e: typeof import('../src/player/engine.ts')) => e.setVolume(v)), [v])
const savedVolume = (page: Page) => page.evaluate(() => localStorage.getItem('coral.volume'))
const withVolume = (revision: number, volume: number, positionMs = 30_000) => ({ ...playing(revision, positionMs), volume })
// The playing device has a volume: the player bar shows its slider.
const withSlider = devices.map((d) => (d.id === desktop ? { ...d, supportsVolume: true } : d))

test.beforeEach(() => test.skip(real, 'a fake hub'))

test('the position has one writer after the hub stops and starts', async ({ page }) => {
  await page.clock.install()
  const hub = await fakeHub(page, (n) => playing(n, n === 1 ? 30_000 : 100_000))
  await page.goto('/albums')
  await mirrored(page, hub, 30)
  await page.clock.runFor(1000)

  await page.evaluate((m) => import(/* @vite-ignore */ m).then((h: typeof import('../src/remote/hub.ts')) => h.stopHub()), hubModule)
  // After stopHub: the clock runs between steps, so a reset before it could see the mirror's last tick.
  await reset(page)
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
  // From the take over on: the mirror may still have ticked once before it (the clock runs between steps).
  const values = await seen(page)
  const after = values.slice(values.findIndex((v) => v < 3))
  expect(Math.max(...after), `writes ${values.join(', ')}`).toBeLessThan(3)
})

// The playing browser closed, and the server hasn't cleared it yet: it answers commands with NoActivePlayer.
test.describe('the player went away', () => {
  const player = (page: Page) => page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  const commands = (hub: { invoked: { target: string; args: unknown[] }[] }) =>
    hub.invoked.filter((i) => i.target === 'Command').map((i) => (i.args[0] as S['PlaybackCommandDto']).kind)
  const audioPaused = (page: Page) => page.evaluate(() => (window as unknown as { __coral: { audio: HTMLAudioElement } }).__coral.audio.paused)

  test('one click on Play plays the album here', async ({ page }) => {
    const hub = await fakeHub(page, (n) => playing(n, 30_000), devices, 'NoActivePlayer')
    await page.goto('/albums')
    await expect(player(page)).toContainText(track.title)
    await page.locator('.cards .card').filter({ hasText: albums[1].name }).click()
    await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()

    await expect(player(page).getByRole('button', { name: 'Pause' })).toBeVisible()
    await expect(player(page)).toContainText(albums[1].tracks[0].title)
    await expect.poll(() => audioPaused(page)).toBe(false)
    // One click: its commands went once, and none again after it played here.
    expect(commands(hub)).toEqual(['SetShuffle', 'PlayTracks'])
    // This browser is the player now: it reports the album's queue and that it plays.
    await expect.poll(() => hub.invoked.findLast((i) => i.target === 'ReportQueue')?.args[0] as { trackId: string }[] | undefined)
      .toEqual(albums[1].tracks.map((t) => expect.objectContaining({ trackId: t.id })))
    await expect.poll(() => (hub.invoked.findLast((i) => i.target === 'ReportState')?.args[0] as S['PlaybackStateReportDto'] | undefined)?.isPlaying).toBe(true)
  })

  test('a double-click on a track sends it once', async ({ page }) => {
    const hub = await fakeHub(page, (n) => playing(n, 30_000))
    await page.goto(`/albums/${albums[1].id}`)
    await expect(player(page)).toContainText(track.title)
    await page.locator('.tracks .tr').nth(1).locator('.t').dblclick()
    // The pause goes last, so a second PlayTracks would be before it
    await player(page).getByRole('button', { name: 'Pause' }).click()
    await expect.poll(() => commands(hub)).toContain('Pause')
    expect(commands(hub)).toEqual(['PlayTracks', 'Pause'])
  })

  test('a pause does nothing here', async ({ page }) => {
    const hub = await fakeHub(page, (n) => playing(n, 30_000), devices, 'NoActivePlayer')
    await page.goto('/albums')
    await expect(player(page)).toContainText(track.title)
    await player(page).getByRole('button', { name: 'Pause' }).click()
    await expect.poll(() => commands(hub)).toEqual(['Pause'])
    // Still a mirror of Studio: it shows Studio playing, nothing plays here, and nothing is reported.
    await expect(player(page).getByRole('button', { name: 'Pause' })).toBeVisible()
    await expect(player(page)).toContainText(track.title)
    expect(await audioPaused(page)).toBe(true)
    expect(hub.invoked.filter((i) => i.target === 'ReportState' || i.target === 'ReportQueue')).toEqual([])
    await expect(page.locator('.toast')).toHaveCount(0)
  })
})

// Another device sends PlayTracks to this browser. The server leaves the tracks it doesn't have out of `tracks`.
test.describe('PlayTracks from another device starts the chosen track', () => {
  const [a, b, c] = albums[1].tracks
  const missing = '00000000-0000-4000-8000-0000000000ff'
  const cases = [
    { name: 'a missing track before it', trackIds: [missing, a.id, b.id, c.id], startIndex: 2, tracks: [a, b, c], plays: 1 },
    { name: 'it is missing: the first', trackIds: [a.id, b.id, missing, c.id], startIndex: 2, tracks: [a, b, c], plays: 0 },
    { name: 'a missing track after it', trackIds: [a.id, b.id, missing, c.id], startIndex: 1, tracks: [a, b, c], plays: 1 },
    { name: 'the same track twice', trackIds: [a.id, missing, b.id, a.id, c.id], startIndex: 3, tracks: [a, b, a, c], plays: 2 },
    { name: 'an index outside the list: the first', trackIds: [a.id, b.id, c.id], startIndex: 3, tracks: [a, b, c], plays: 0 },
  ]
  for (const t of cases) {
    test(t.name, async ({ page }) => {
      const hub = await fakeHub(page, (n) => playing(n, 30_000))
      await page.goto('/albums')
      const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
      await expect(player).toContainText(track.title)
      // This browser becomes the player, paused, and then gets the command.
      hub.send('TakeOver', { state: { ...playing(2, 2000), isPlaying: false }, queue, play: false, transferId: '00000000-0000-4000-8000-0000000000e9' })
      await expect(player.getByRole('button', { name: 'Play', exact: true })).toBeVisible()
      hub.send('ExecuteCommand', { kind: 'PlayTracks', trackIds: t.trackIds, startIndex: t.startIndex, tracks: t.tracks, context: null })

      await expect(player).toContainText(t.tracks[t.plays].title)
      // What this browser reports: the queue, and which of its items plays.
      const last = (target: string) => hub.invoked.findLast((i) => i.target === target)?.args[0]
      await expect.poll(() => {
        const items = last('ReportQueue') as S['QueueItemReportDto'][] | undefined
        const state = last('ReportState') as S['PlaybackStateReportDto'] | undefined
        return { queue: items?.map((i) => i.trackId), plays: items?.findIndex((i) => i.itemId === state?.currentItemId) }
      }).toEqual({ queue: t.tracks.map((x) => x.id), plays: t.plays })
    })
  }
})

test.describe('the volume of the playing device', () => {
  test('a report from before the change doesn’t move the slider back', async ({ page }) => {
    await page.clock.install()
    const hub = await fakeHub(page, () => withVolume(1, 0.2), withSlider)
    await page.goto('/albums')
    await mirrored(page, hub, 30)
    expect(await shownVolume(page)).toBe(0.2)

    await setVolume(page, 0.9)
    await page.clock.runFor(300)
    expect(hub.volumesSent).toEqual([0.9])
    // A report sent before the command landed: still 20%. Its new position shows it has arrived.
    hub.send('StateChanged', withVolume(2, 0.2, 60_000))
    await expect.poll(async () => Math.round((await seen(page)).at(-1) ?? -1)).toBe(60)
    expect(await shownVolume(page)).toBe(0.9)
    // The player took it.
    hub.send('StateChanged', withVolume(3, 0.9, 90_000))
    await expect.poll(async () => Math.round((await seen(page)).at(-1) ?? -1)).toBe(90)
    await page.clock.runFor(1000)
    expect(await shownVolume(page)).toBe(0.9)
  })

  test('with no answer the slider goes back to the player’s volume after 1 s', async ({ page }) => {
    await page.clock.install()
    const hub = await fakeHub(page, () => withVolume(1, 0.2), withSlider)
    await page.goto('/albums')
    await mirrored(page, hub, 30)
    // Stop the clock: on a busy machine the real time between steps would run out the 1 s by itself.
    // (2 s ahead, so the time it takes to ask is never past it.)
    await page.clock.pauseAt(await page.evaluate(() => Date.now() + 2000))
    await setVolume(page, 0.9)
    await page.clock.runFor(900)
    expect(hub.volumesSent).toEqual([0.9])
    expect(await shownVolume(page)).toBe(0.9)
    await page.clock.runFor(200)
    expect(await shownVolume(page)).toBe(0.2)
  })

  test('mirroring leaves this browser’s own volume', async ({ page }) => {
    await page.addInitScript(() => { if (!sessionStorage.getItem('seeded')) { localStorage.setItem('coral.volume', '0.5'); sessionStorage.setItem('seeded', '1') } })
    await page.clock.install()
    const hub = await fakeHub(page, (n) => withVolume(n, 0.3), withSlider)
    await page.goto('/albums')
    await mirrored(page, hub, 30)
    expect(await shownVolume(page)).toBe(0.3)
    expect(await savedVolume(page)).toBe('0.5')
    await setVolume(page, 0.7)
    await page.clock.runFor(300)
    expect(hub.volumesSent).toEqual([0.7])
    expect(await savedVolume(page)).toBe('0.5')

    // Signed out: this browser's own volume shows again.
    await page.evaluate((m) => import(/* @vite-ignore */ m).then((h: typeof import('../src/remote/hub.ts')) => h.stopHub()), hubModule)
    expect(await shownVolume(page)).toBe(0.5)

    // Taking over keeps the session's volume, as before.
    await page.evaluate((m) => import(/* @vite-ignore */ m).then((h: typeof import('../src/remote/hub.ts')) => h.startHub()), hubModule)
    await expect.poll(() => hub.registrations).toBe(2)
    await expect.poll(() => shownVolume(page)).toBe(0.3)
    hub.send('TakeOver', { state: { ...withVolume(3, 0.3), isPlaying: false }, queue, play: false, transferId: '00000000-0000-4000-8000-0000000000e9' })
    await expect.poll(() => savedVolume(page)).toBe('0.3')
    expect(await shownVolume(page)).toBe(0.3)
  })

  test('mute shows on both sides', async ({ page, isMobile }) => {
    test.skip(isMobile, 'the phone’s player bar has no volume')
    await page.clock.install()
    const hub = await fakeHub(page, () => withVolume(1, 0.4), withSlider)
    await page.goto('/albums')
    await mirrored(page, hub, 30)
    await expect(page.getByRole('slider', { name: 'Volume', exact: true })).toHaveAttribute('aria-valuetext', '40%')

    hub.send('StateChanged', withVolume(2, 0))
    await expect(page.getByRole('button', { name: 'Unmute' })).toBeVisible()
    hub.send('StateChanged', withVolume(3, 0.4))
    await page.getByRole('button', { name: 'Mute' }).click()
    await page.clock.runFor(300)
    expect(hub.volumesSent).toEqual([0])
    await expect(page.getByRole('button', { name: 'Unmute' })).toBeVisible()
  })

  for (const where of ['player bar', 'Play on menu'] as const) {
    test(`a drag on the ${where} sends the volume during the drag, at most every 150 ms`, { tag: '@firefox' }, async ({ page, isMobile }) => {
      test.skip(isMobile, 'the big-screen player bar and its menu')
      await page.clock.install()
      const hub = await fakeHub(page, () => withVolume(1, 0.2), withSlider)
      if (where === 'Play on menu') await page.setViewportSize({ width: 834, height: 800 })
      await page.goto('/albums')
      await mirrored(page, hub, 30)
      let slider = page.getByRole('slider', { name: 'Volume', exact: true })
      if (where === 'Play on menu') {
        await page.getByRole('button', { name: 'Play on, playing on Studio' }).click()
        slider = page.getByRole('menu', { name: 'Play on' }).getByRole('slider', { name: 'Volume on Studio' })
      }
      await expect(slider).toHaveAttribute('aria-valuetext', '20%')
      // The clock stands still: each step below moves it 50 ms.
      await page.clock.pauseAt(await page.evaluate(() => Date.now() + 2000))
      const box = (await slider.boundingBox())!
      const at = (share: number) => [box.x + box.width * share, box.y + box.height / 2] as const
      const steps = [0.3, 0.35, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65, 0.7, 0.75, 0.8]
      const sentAfter: number[] = []
      await page.mouse.move(...at(steps[0]))
      await page.mouse.down()
      for (const [i, share] of steps.entries()) {
        if (i > 0) await page.mouse.move(...at(share))
        await page.clock.runFor(50)
        // Hub messages take a moment to reach the test.
        if (i === 0) await expect.poll(() => hub.volumesSent.length).toBe(1)
        sentAfter.push(hub.volumesSent.length)
      }
      // Sent during the drag, before the release.
      expect(sentAfter.at(-1), hub.volumesSent.join(", ")).toBeGreaterThanOrEqual(3)
      await page.mouse.up()
      await page.clock.runFor(200)
      // Firefox gives whole pixels, so a volume can be one pixel off.
      const off = (volume: number | undefined, share: number) => Math.abs((volume ?? NaN) - share)
      await expect.poll(() => off(hub.volumesSent.at(-1), 0.8)).toBeLessThanOrEqual(1 / box.width)
      const sent = hub.volumesSent
      expect(off(sent[0], 0.3)).toBeLessThanOrEqual(1 / box.width)
      // 11 moves in 550 ms: the first at once, then one per 150 ms at most.
      expect(sent.length, sent.join(", ")).toBeLessThanOrEqual(5)
    })
  }

  test('the Play on menu shows the volume only where the player bar has none', async ({ page, isMobile }) => {
    test.skip(isMobile, 'the big-screen player bar, at both sides of 1024')
    await page.clock.install()
    const hub = await fakeHub(page, () => withVolume(1, 0.4), withSlider)
    await page.goto('/albums')
    await mirrored(page, hub, 30)
    const pill = page.getByRole('button', { name: 'Play on, playing on Studio' })
    const menu = page.getByRole('menu', { name: 'Play on' })
    const barSlider = page.getByRole('slider', { name: 'Volume', exact: true })
    const menuSlider = menu.getByRole('slider', { name: 'Volume on Studio' })
    for (const [width, bar] of [[1024, true], [1023, false], [834, false], [1280, true]] as const) {
      await page.setViewportSize({ width, height: 800 })
      await pill.click()
      await expect(menu.getByRole('menuitemradio', { name: 'Studio' })).toHaveAttribute('aria-checked', 'true')
      // Always one slider: the bar's, else the menu's.
      await expect(barSlider, `${width}`).toBeVisible({ visible: bar })
      await expect(menuSlider, `${width}`).toHaveCount(bar ? 0 : 1)
      await page.keyboard.press('Escape')
      await expect(menu).toHaveCount(0)
    }
  })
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
    // While the page loads again, evaluate can fail ("context was destroyed"): that counts as not loaded yet.
    await expect.poll(() => page.evaluate(() => 'before' in window).catch(() => true)).toBe(false)
  })
})

test('reordering the playlist another device plays moves its queue', async ({ page, isMobile }) => {
  test.skip(isMobile, 'a phone has no Alt+Up')
  const items = [0, 1, 2].map((i): S['QueueItemDto'] => {
    const t = albums[0].tracks[i]
    return { itemId: `00000000-0000-4000-8000-0000000000e${i + 1}`, trackId: t.id, auto: false, playlistId, track: t }
  })
  const id = (n: number) => items[n - 1].itemId
  const hub = await fakeHub(page, (n) => ({ ...playing(n, 1000), currentItemId: id(2) }), devices, undefined, { queueRevision: 1, items })
  const moves = () => hub.invoked.filter((i) => i.target === 'Command').map((i) => i.args[0] as S['PlaybackCommandDto'])
    .map((c) => ({ kind: c.kind, item: c.itemId, after: c.afterItemId }))
  await page.goto('/')
  await page.evaluate(([list, ...trackIds]) => fetch(`/api/playlists/${list}/tracks`, {
    method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ trackIds }),
  }), [playlistId, items[1].trackId, items[2].trackId])
  await page.goto(`/playlists/${playlistId}`)
  const row = (n: number) => page.locator('.own-rows').getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
  await expect(row(2)).toHaveClass(/playing/)

  // The playing track goes below the next one, as with a drag, and then two moves faster than the player answers
  await row(2).focus()
  await page.keyboard.press('Alt+ArrowDown')
  await expect.poll(moves).toEqual([{ kind: 'Move', item: id(2), after: id(3) }])
  await row(1).focus()
  await page.keyboard.press('Alt+ArrowDown')
  await page.keyboard.press('Alt+ArrowDown')
  await expect.poll(() => moves().slice(1)).toEqual([
    { kind: 'Move', item: id(1), after: id(3) }, { kind: 'Move', item: id(1), after: id(2) },
  ])
  // It stays the remote: no audio starts here
  await expect(row(2)).toHaveClass(/playing/)
})
