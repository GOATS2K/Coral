import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'

/** What /hubs/library tells: a scan moved on, or finished. */
export type LibraryListener = { progress?: () => void; complete?: () => void }

const listeners = new Set<LibraryListener>()
let conn: HubConnection | null = null

/**
 * Listens to /hubs/library. Every listener shares one connection: it starts with the first and stops with the last.
 * Returns the unsubscribe, for an effect's cleanup.
 */
export function onLibrary(l: LibraryListener) {
  listeners.add(l)
  if (!conn) {
    const c = new HubConnectionBuilder().withUrl('/hubs/library').withAutomaticReconnect().configureLogging(LogLevel.Warning).build()
    c.on('LibraryScanProgress', () => listeners.forEach((x) => x.progress?.()))
    c.on('LibraryScanComplete', () => listeners.forEach((x) => x.complete?.()))
    c.start().catch((e: unknown) => console.warn('[library hub]', e))
    conn = c
  }
  return () => {
    listeners.delete(l)
    if (listeners.size || !conn) return
    void conn.stop()
    conn = null
  }
}
