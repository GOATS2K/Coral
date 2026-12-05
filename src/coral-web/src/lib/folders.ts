import { useEffect, useState } from 'react'
import { api, get, type Schemas } from '../api/client'
import { useLoad } from './hooks'

type Folder = Schemas['MusicFolderDto']

/** "1,234 tracks", or the running scan's progress. */
export function folderStatus(f: Folder) {
  if (!f.scan || f.scan.completedAt) return `${f.trackCount.toLocaleString('en-GB')} tracks`
  const done = f.scan.tracksAdded + f.scan.tracksUpdated
  return f.scan.expectedTracks ? `Scanning · ${done.toLocaleString('en-GB')} of ${f.scan.expectedTracks.toLocaleString('en-GB')}` : 'Scanning'
}

/**
 * The music folders, refreshed every two seconds while a scan runs. A scan the server starts after an add or a
 * "scan now" may not show for a moment, so watch() keeps refreshing for a few seconds to catch it (Overseer finding:
 * onboarding stayed at "0 tracks").
 */
export function useMusicFolders() {
  const folders = useLoad(() => get(api.GET('/api/music-folders')), [])
  const [watching, setWatching] = useState(0)
  const running = (folders.data ?? []).some((f) => f.scan && !f.scan.completedAt)
  const busy = running || watching > 0
  const { reload } = folders

  useEffect(() => {
    if (!busy) return
    const t = setInterval(reload, 2000)
    return () => clearInterval(t)
  }, [busy, reload])

  const watch = (ms = 6000) => {
    reload()
    setWatching((n) => n + 1)
    setTimeout(() => setWatching((n) => n - 1), ms)
  }
  return { folders, busy, watch }
}

/**
 * The folder field's placeholder, by the server's OS (README 9c6b3ae). system-info doesn't report the OS yet (an
 * additive `os` field is requested); until it does, or if it fails, it's the generic path.
 */
export function useFolderPlaceholder() {
  const info = useLoad(() => get(api.GET('/api/Onboarding/system-info')), [])
  const os = (info.data as { os?: string } | undefined)?.os
  return os === 'Windows' ? 'C:\\Music' : os === 'MacOS' ? '/Users/you/Music' : os === 'Linux' ? '/srv/music' : '/path/to/music'
}
