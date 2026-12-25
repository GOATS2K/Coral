import { useEffect, useState } from 'react'
import type { Schemas } from '../api/client'
import { keys, loadMusicFolders } from '../api/queries'
import { plural } from './format'
import { useServer } from './hooks'
import { onLibrary } from './libraryHub'

type Folder = Schemas['MusicFolderDto']

const n = (v: number) => v.toLocaleString('en-GB')

/** The scan a row shows: counted and reading (scan), else waiting or listing (pendingScan, from newer servers). */
export const shownScan = (f: Folder) => {
  const s = f.scan ?? f.pendingScan
  return s && !s.completedAt ? s : null
}

/** "1,234 tracks", "Removing", "Waiting to scan", or the scan's progress. A server without phase gives "Scanning". */
export function folderStatus(f: Folder) {
  if (f.removing) return 'Removing'
  const s = shownScan(f)
  if (!s) return f.scanHeld ? 'Waiting to scan' : plural(f.trackCount, 'track')
  if (s.phase === 'Waiting') return 'Waiting to scan'
  if (s.phase === 'Listing') return s.filesFound ? `Scanning · ${n(s.filesFound)} files found` : 'Scanning'
  return s.expectedTracks ? `Scanning · ${n(s.tracksAdded + s.tracksUpdated)} of ${n(s.expectedTracks)}` : 'Scanning'
}

/**
 * The music folders, refreshed every two seconds while a folder scans, waits to scan, waits for the GPU answer or is being removed.
 * The server lists a scan from the moment it is queued, so a reload after an add shows it.
 */
export function useFolderScans(enabled = true) {
  const [busy, setBusy] = useState(false)
  const folders = useServer(keys.musicFolders, loadMusicFolders, { enabled, refetchInterval: busy ? 2000 : false })
  const scanning = (folders.data ?? []).some((f) => shownScan(f))
  const waiting = scanning || (folders.data ?? []).some((f) => f.scanHeld || f.removing)
  if (busy !== waiting) setBusy(waiting)
  return { folders, scanning, reload: folders.reload }
}

/** Settings › Music folders: also read again as the hub tells of any scan, so the counts move. */
export function useMusicFolders() {
  const { folders, scanning, reload } = useFolderScans()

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
