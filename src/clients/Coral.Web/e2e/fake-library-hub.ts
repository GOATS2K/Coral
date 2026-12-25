import type { Page, WebSocketRoute } from '@playwright/test'

// A fake /hubs/library for the tests (routeWebSocket): no real server.

const rs = '\x1e'

/**
 * A fake /hubs/library. While `down`, negotiate answers 503. `send` pushes a message with its arguments; `drop` closes
 * the socket. `running` is what GetProgress answers.
 * `connections` counts once that answer is sent, so it can't clear a scan a test sends after.
 */
export async function fakeLibraryHub(page: Page) {
  const hub = { down: false, failed: 0, connections: 0, socket: null as WebSocketRoute | null, running: [] as unknown[] }
  await page.route((u) => u.pathname === '/hubs/library/negotiate', (r) => {
    if (hub.down) { hub.failed++; return r.fulfill({ status: 503 }) }
    return r.fulfill({
      json: { negotiateVersion: 1, connectionId: 'c', connectionToken: 't', availableTransports: [{ transport: 'WebSockets', transferFormats: ['Text'] }] },
    })
  })
  await page.routeWebSocket((u) => u.pathname === '/hubs/library', (ws) => {
    ws.onMessage((data) => {
      for (const part of String(data).split(rs).filter(Boolean)) {
        const m = JSON.parse(part) as { protocol?: string; target?: string; invocationId?: string }
        if (m.target === 'GetProgress') {
          ws.send(JSON.stringify({ type: 3, invocationId: m.invocationId, result: hub.running }) + rs)
          hub.connections++
        }
        if (!m.protocol) continue
        ws.send(`{}${rs}`)
        hub.socket = ws
      }
    })
  })
  return Object.assign(hub, {
    send: (target: string, ...args: unknown[]) => hub.socket?.send(JSON.stringify({ type: 1, target, arguments: args }) + rs),
    drop: () => hub.socket?.close({ code: 1011, reason: 'server update' }),
  })
}

/** A LibraryScanProgress of one scan: `batches` saved so far, and whether every track is saved. */
export const scanProgress = (batches: number, indexingDone = false) => ({
  requestId: '00000000-0000-4000-8000-00000000a001', libraryName: 'Music', expectedTracks: 160, tracksAdded: batches * 50,
  tracksUpdated: 0, tracksDeleted: 0, embeddingsCompleted: 0, indexingDone, counted: true, fromFileWatcher: false,
  batchesSaved: batches, phase: indexingDone ? 'Analysing' : 'Reading', filesFound: 160, trigger: 'LibraryAdded',
})

/** A scan's progress, from its start. `n` tells the scans apart. */
export const scan = (n: number, more: object = {}) => ({
  ...scanProgress(0), requestId: `00000000-0000-4000-8000-00000000b00${n}`, expectedTracks: 0, counted: false, phase: 'Listing', filesFound: 0, ...more,
})
