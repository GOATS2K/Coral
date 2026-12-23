import { useEffect, useState } from 'react'
import { api, get, type Schemas } from '../api/client'
import { keys } from '../api/queries'
import { plural } from './format'
import { useServer } from './hooks'
import { onLibrary } from './libraryHub'

type Folder = Schemas['MusicFolderDto']

const n = (v: number) => v.toLocaleString('en-GB')

/** The scan a row shows: counted and reading (scan), else waiting or listing (pendingScan, from newer servers). */
const shownScan = (f: Folder) => {
  const s = f.scan ?? f.pendingScan
  return s && !s.completedAt ? s : null
}

/** "1,234 tracks", "Waiting to scan", or the scan's progress. A server without phase gives "Scanning". */
export function folderStatus(f: Folder) {
  const s = shownScan(f)
  if (!s) return f.scanHeld ? 'Waiting to scan' : plural(f.trackCount, 'track')
  if (s.phase === 'Waiting') return 'Waiting to scan'
  if (s.phase === 'Listing') return s.filesFound ? `Scanning · ${n(s.filesFound)} files found` : 'Scanning'
  return s.expectedTracks ? `Scanning · ${n(s.tracksAdded + s.tracksUpdated)} of ${n(s.expectedTracks)}` : 'Scanning'
}

/**
 * The music folders, refreshed every two seconds while a folder scans, waits to scan or waits for the GPU answer.
 * The server lists a scan from the moment it is queued, so a reload after an add shows it.
 */
export function useMusicFolders() {
  const [busy, setBusy] = useState(false)
  const folders = useServer(keys.musicFolders, () => get(api.GET('/api/music-folders')), { refetchInterval: busy ? 2000 : false })
  const scanning = (folders.data ?? []).some((f) => shownScan(f))
  const waiting = scanning || (folders.data ?? []).some((f) => f.scanHeld)
  if (busy !== waiting) setBusy(waiting)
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

  return { folders, scanning, reload }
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
