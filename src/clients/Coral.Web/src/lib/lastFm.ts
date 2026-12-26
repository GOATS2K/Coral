import { useState } from 'react'
import { api, APIError, get, type Schemas } from '../api/client'
import { keys, queryClient } from '../api/queries'
import { useServer } from './hooks'

/** The user's Last.fm account (GET /api/integrations/lastfm). */
export type LastFmStatus = Schemas['LastFmDto']

/** The status; read every 2 seconds while the user is on Last.fm's page. */
export function useLastFm() {
  const [waiting, setWaiting] = useState(false)
  const status = useServer(keys.lastFm, () => get(api.GET('/api/integrations/lastfm')), { refetchInterval: waiting ? 2000 : false })
  const now = status.data?.state === 'Waiting'
  if (now !== waiting) setWaiting(now)
  return status.data
}

const refresh = () => queryClient.invalidateQueries({ queryKey: keys.lastFm })

/** Opens Last.fm's page in a new tab. False when Coral can't reach Last.fm. */
export async function connect() {
  // Opened in the click, before the address is there: a browser blocks a tab that opens later.
  const tab = window.open('about:blank')
  try {
    const { url } = await get(api.POST('/api/integrations/lastfm/connect'))
    if (tab) {
      tab.opener = null
      tab.location.href = url
    } else {
      // Tabs are blocked: Coral finishes connecting while this page is away.
      location.href = url
    }
  } catch (e) {
    tab?.close()
    if (e instanceof APIError && e.status === 424) return false
    throw e
  } finally {
    await refresh()
  }
  return true
}

/** Stops waiting for Last.fm's page, or disconnects. */
export async function disconnect() {
  await get(api.DELETE('/api/integrations/lastfm'))
  await refresh()
}

/** The answer to the offer to send the plays from before the connection. */
export async function answerOffer(send: boolean) {
  await get(api.POST('/api/integrations/lastfm/recent-plays', { body: { send } }))
  await refresh()
}
