import { useEffect, useState } from 'react'
import { api, get, type Schemas } from '../api/client'
import { keys } from '../api/queries'
import { plural } from './format'
import { useServer } from './hooks'
import { onLibrary } from './libraryHub'

type Folder = Schemas['MusicFolderDto']

/** "1,234 tracks", or the running scan's progress. */
export function folderStatus(f: Folder) {
  if (!f.scan || f.scan.completedAt) return plural(f.trackCount, 'track')
  const done = f.scan.tracksAdded + f.scan.tracksUpdated
  return f.scan.expectedTracks ? `Scanning · ${done.toLocaleString('en-GB')} of ${f.scan.expectedTracks.toLocaleString('en-GB')}` : 'Scanning'
}

/**
 * The music folders, refreshed every two seconds while a scan runs. A scan the server starts after an add or a
 * "scan now" may not show for a moment, so watch() keeps refreshing for a few seconds to catch it.
 * Without this, onboarding stayed at "0 tracks".
 */
export function useMusicFolders() {
  const [watching, setWatching] = useState(0)
  const [busy, setBusy] = useState(false)
  const folders = useServer(keys.musicFolders, () => get(api.GET('/api/music-folders')), { refetchInterval: busy ? 2000 : false })
  const running = (folders.data ?? []).some((f) => f.scan && !f.scan.completedAt)
  if (busy !== (running || watching > 0)) setBusy(running || watching > 0)
  const { reload } = folders

  // Scans from anywhere (another client, the API, the file watcher) come in over /hubs/library,
  // so the count also moves for scans this page didn't start. Progress reloads at most once a second.
  useEffect(() => {
    let last = 0
    return onLibrary({
      progress: () => {
        if (Date.now() - last < 1000) return
        last = Date.now()
        reload()
      },
      complete: reload,
      reconnected: reload,
    })
  }, [reload])

  const watch = (ms = 6000) => {
    reload()
    setWatching((n) => n + 1)
    setTimeout(() => setWatching((n) => n - 1), ms)
  }
  return { folders, busy, watch }
}

/**
 * The folder field's placeholder, by the server's OS. system-info doesn't report the OS yet (an
 * additive `os` field is requested); until it does, or if it fails, it's the generic path.
 */
export function useFolderPlaceholder() {
  const info = useServer(keys.systemInfo, () => get(api.GET('/api/Onboarding/system-info')))
  const os = (info.data as { os?: string } | undefined)?.os
  return os === 'Windows' ? 'C:\\Music' : os === 'MacOS' ? '/Users/you/Music' : os === 'Linux' ? '/srv/music' : '/path/to/music'
}
