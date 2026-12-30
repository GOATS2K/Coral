import { useAtomValue } from 'jotai'
import { api, APIError, get } from '../api/client'
import { keys } from '../api/queries'
import { offlineAtom } from '../state/net'
import { userAtom } from '../state/atoms'
import { useServer } from './hooks'
import { serverAbout, versionError, type ServerAbout } from './version'

/** GET /api/Version with the newest release. Never fails: an error reads Offline, Older version or Unknown. */
const load = (): Promise<ServerAbout> => get(api.GET('/api/Version')).then(
  serverAbout,
  (e: unknown) => ({ text: versionError(e instanceof APIError ? e.status : -1) }),
)

/** Settings › About's Server row. It asks again on every open. */
export const useServerAbout = () => useServer(keys.serverVersion, load, { staleTime: 0 }).data

/**
 * The bubble on the avatar: the server has an update, and this user is an admin, who can install it. Asks every hour, and
 * when the server is back: that can be its update.
 */
export function useServerUpdate(): boolean {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const offline = useAtomValue(offlineAtom)
  return !!useServer(keys.serverVersion, load, { enabled: admin && !offline, refetchInterval: 60 * 60_000 }).data?.update && admin
}
