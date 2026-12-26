import type { Schemas } from '../api/client'
import { HubConnectionBuilder, HubConnectionState, LogLevel, type HubConnection } from '@microsoft/signalr'

/**
 * The part of the server's ScanProgressDto the app reads: the scan, how often it saved tracks, all saved, and for
 * Home's scan card how far it is.
 */
export type ScanMoved = {
  requestId: string; batchesSaved: number; indexingDone: boolean
  counted: boolean; fromFileWatcher: boolean; expectedTracks: number; tracksAdded: number; tracksUpdated: number
  filesFound: number; phase: Schemas['ScanPhase']; trigger: Schemas['ScanTrigger']
}

/**
 * What /hubs/library tells: a scan moved on, or finished, or a mix's tracklist changed (`mix`), or its search moved on. `reconnected`: the
 * connection is back after it was down (or the first start failed), so a scan may have finished unheard.
 * `running`: the scans that run now, each time it connects. `ended`: one scan finished or failed.
 */
export type LibraryListener = {
  progress?: (scan: ScanMoved) => void; complete?: () => void; reconnected?: () => void
  running?: (scans: ScanMoved[]) => void; ended?: (requestId: string) => void; mix?: (trackId: string) => void
  mixMoved?: (trackId: string, progress: Schemas['MixProgressDto']) => void
}

const listeners = new Set<LibraryListener>()
let conn: HubConnection | null = null

// Vite's dev server: a hot update runs this module again next to the old one, and the old connection and its retry
// keep going. Load the whole page again in its place, as remote/hub.ts does.
if (import.meta.hot) import.meta.hot.accept(() => location.reload())

/** 1, 2, 4 … s, capped at 30 s, and never gives up: a server update can take over a minute. */
const retryDelay = (attempt: number) => Math.min(30_000, 1000 * 2 ** attempt)

/**
 * Listens to /hubs/library. Every listener shares one connection: it starts with the first and stops with the last.
 * Returns the unsubscribe, for an effect's cleanup.
 */
export function onLibrary(l: LibraryListener) {
  listeners.add(l)
  if (!conn) {
    const c = new HubConnectionBuilder()
      .withUrl('/hubs/library')
      .withAutomaticReconnect({ nextRetryDelayInMilliseconds: (r) => retryDelay(r.previousRetryCount) })
      .configureLogging(LogLevel.Warning)
      .build()
    c.on('LibraryScanProgress', (scan: ScanMoved) => listeners.forEach((x) => x.progress?.(scan)))
    c.on('LibraryScanComplete', () => listeners.forEach((x) => x.complete?.()))
    const ended = (scan: { requestId: string }) => listeners.forEach((x) => x.ended?.(scan.requestId))
    c.on('LibraryScanComplete', ended)
    c.on('LibraryScanFailed', ended)
    c.on('MixChanged', (trackId: string) => listeners.forEach((x) => x.mix?.(trackId)))
    c.on('MixMoved', (trackId: string, progress: Schemas['MixProgressDto']) => listeners.forEach((x) => x.mixMoved?.(trackId, progress)))
    c.onreconnected(() => { listeners.forEach((x) => x.reconnected?.()); void tellRunning(c) })
    conn = c
    void connect(c, 0)
  }
  return () => {
    listeners.delete(l)
    if (listeners.size || !conn) return
    void conn.stop()
    conn = null
  }
}

/** The first start. If it fails, tries again until it works; a wait does nothing once this connection is gone. */
async function connect(c: HubConnection, attempt: number) {
  try {
    await c.start()
    if (attempt > 0) listeners.forEach((x) => x.reconnected?.())
    void tellRunning(c)
  } catch (e) {
    if (conn !== c) return
    console.warn('[library hub] can’t connect, trying again', e)
    setTimeout(() => { if (conn === c && c.state === HubConnectionState.Disconnected) void connect(c, attempt + 1) }, retryDelay(attempt))
  }
}

async function tellRunning(c: HubConnection) {
  let scans: ScanMoved[] = []
  try {
    scans = await c.invoke<ScanMoved[]>('GetProgress')
  } catch (e) {
    console.warn('[library hub] the running scans', e)
  }
  if (conn === c) listeners.forEach((x) => x.running?.(scans))
}
