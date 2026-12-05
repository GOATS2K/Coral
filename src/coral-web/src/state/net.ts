import { atom, getDefaultStore } from 'jotai'

/** The server stopped answering mid-session (Round W6): the offline card shows until it answers again. */
export const offlineAtom = atom(false)
/** A page is showing its own "couldn't load" message, so the offline card would repeat it. */
export const pageErrorAtom = atom(0)

const store = getDefaultStore()
let timer: ReturnType<typeof setTimeout> | null = null

/** Statuses the dev proxy (or a reverse proxy) answers with when the server behind it is down. */
export const unreachable = (status: number) => status === 502 || status === 503 || status === 504

export function setOffline(off: boolean) {
  if (store.get(offlineAtom) === off) return
  store.set(offlineAtom, off)
  if (off) schedule(5000)
  else if (timer) { clearTimeout(timer); timer = null }
}

function schedule(ms: number) {
  if (timer) clearTimeout(timer)
  timer = setTimeout(() => void ping(), ms)
}

/** Whether the server answers at all (Round W10's Try again and its 10 s retry before sign-in). */
export async function reachable() {
  try {
    return !unreachable((await fetch('/api/Auth/status', { credentials: 'include' })).status)
  } catch {
    return false
  }
}

/** Reconnects on its own: asks the server every 5 seconds while it's away. Try again asks now. */
export async function ping() {
  try {
    const r = await fetch('/api/Auth/status', { credentials: 'include' })
    if (!unreachable(r.status)) return setOffline(false)
  } catch {
    // still away
  }
  if (store.get(offlineAtom)) schedule(5000)
}
