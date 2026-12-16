import { HubConnectionBuilder, LogLevel, type HubConnection } from '@microsoft/signalr'

/** What /hubs/library tells: a scan moved on, or finished. */
export type LibraryListener = { progress?: () => void; complete?: () => void }

type HubState = { listeners: Set<LibraryListener>; conn: HubConnection | null }
// A hot update (bun dev) runs this module again: it keeps the same listeners and connection, so there is never a second one.
const state: HubState = (import.meta.hot?.data as { libraryHub?: HubState } | undefined)?.libraryHub ?? { listeners: new Set(), conn: null }
if (import.meta.hot) (import.meta.hot.data as { libraryHub?: HubState }).libraryHub = state
const { listeners } = state

/**
 * Listens to /hubs/library. Every listener shares one connection: it starts with the first and stops with the last.
 * Returns the unsubscribe, for an effect's cleanup.
 */
export function onLibrary(l: LibraryListener) {
  listeners.add(l)
  if (!state.conn) {
    const c = new HubConnectionBuilder().withUrl('/hubs/library').withAutomaticReconnect().configureLogging(LogLevel.Warning).build()
    c.on('LibraryScanProgress', () => listeners.forEach((x) => x.progress?.()))
    c.on('LibraryScanComplete', () => listeners.forEach((x) => x.complete?.()))
    c.start().catch((e: unknown) => console.warn('[library hub]', e))
    state.conn = c
  }
  return () => {
    listeners.delete(l)
    if (listeners.size || !state.conn) return
    void state.conn.stop()
    state.conn = null
  }
}
