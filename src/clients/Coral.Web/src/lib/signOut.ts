import { getDefaultStore } from 'jotai'
import { api, newSession } from '../api/client'
import { clearUserData } from '../api/queries'
import * as engine from '../player/engine'
import { userAtom } from '../state/atoms'
import { signedOutKey } from './device'

/** The longest Sign out waits for the server. The last play's report gets the first second of it (finishPlay). */
const longestWait = 2000

/** The logout request under way, which can outlive the wait. */
let logout: AbortController | null = null
/** Sign out was clicked and still shows Settings. */
let waiting = false

/**
 * Asks the server to end the session, after `before`. keepalive: the request goes on when the page closes.
 * Never fails: the user is signed out here whatever the server says.
 */
export async function endSession(before?: Promise<unknown>) {
  logout?.abort()
  const { signal } = logout = new AbortController()
  try {
    await before
    await api.POST('/api/Auth/logout', { keepalive: true, signal })
  } catch (e) {
    if (!signal.aborted) console.warn('[sign out]', e)
  }
}

/**
 * Shows the sign-in screen, at the latest after `longestWait`, and stays there: nothing signs in until the user does.
 * The play reports first, while the session is still valid.
 */
export async function signOut() {
  if (waiting) return
  waiting = true
  localStorage.setItem(signedOutKey, '1')
  const ended = endSession(engine.finishPlay())
  const signal = logout?.signal
  await Promise.race([ended, new Promise<void>((done) => {
    setTimeout(done, longestWait)
    signal?.addEventListener('abort', () => done())
  })])
  waiting = false
  engine.reset()
  clearUserData()
  getDefaultStore().set(userAtom, null)
}

/**
 * Call before a sign-in is sent. Drops the old session's logout: its late answer clears the cookie, which by then is
 * the new session's. The server still ends the old session when it has the request.
 */
export function signingIn() {
  logout?.abort()
  logout = null
  newSession()
}
