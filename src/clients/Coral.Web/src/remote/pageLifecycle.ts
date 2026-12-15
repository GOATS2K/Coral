/**
 * What the Play on hub does when the page goes away and comes back. No Jotai, DOM or API client imports, so the
 * bun test runner can load it (tests/clients/Coral.Web.Tests); hub.ts wires it to pagehide and pageshow.
 */

export const leaveUrl = '/api/remote/leave'

/**
 * pagehide (the tab closes, navigates away or goes into the back/forward cache): tell the server this connection is
 * gone, so a player that closes leaves Play on at once. A socket that only drops waits for the server's grace.
 */
export function onPageHide(p: {
  connected: boolean
  connectionId: string | null | undefined
  sendBeacon: (url: string, data: Blob) => boolean
}) {
  if (!p.connected || !p.connectionId) return
  p.sendBeacon(leaveUrl, new Blob([JSON.stringify({ connectionId: p.connectionId })], { type: 'application/json' }))
}

/** pageshow: back from the back/forward cache, register again, since the server dropped this connection on pagehide. */
export function onPageShow(p: { persisted: boolean; register: () => void }) {
  if (p.persisted) p.register()
}
