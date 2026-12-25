import { keepPreviousData, useQueries, useQuery } from '@tanstack/react-query'
import { useEffect, useState } from 'react'
import { api, APIError, get, unreachableMessage, type Schemas } from '../api/client'
import { foldersAdded, keys, loadMusicFolders, loadSystemInfo } from '../api/queries'

type OS = Schemas['OperatingSystem'] | undefined
type Problem = Schemas['FolderProblem']

/** What albums without a name are called: the folder's name, or Unknown Album. */
export type Names = Schemas['AlbumsWithoutName']

/** A folder picked in the wizard. Coral only counts its tracks; nothing is added before Done. */
export interface PickedFolder { path: string; names: Names; tracks: number; counted: boolean; error?: string
  /** Coral has folders inside this one, and it can be combined with them. */
  canCombine: boolean
  /** The user chose Combine: Done takes these folders into this one. */
  combineWith?: string[]
}

/** A path as it is typed or pasted: Windows' "Copy as path" puts quotation marks around it. */
const typedPath = (p: string) => p.trim().replace(/^"(.*)"$/, '$1').trim()

/** The path up to its last folder, and that folder with the separator before it. */
export function splitPath(path: string): [string, string] {
  const windows = isWindowsPath(path)
  const p = path.replace(windows ? /[\\/]+$/ : /\/+$/, '')
  const cut = Math.max(p.lastIndexOf('/'), windows ? p.lastIndexOf('\\') : -1)
  return cut > 0 ? [path.slice(0, cut), path.slice(cut)] : ['', path]
}

/** The path's last folder. A drive or "/" is its own name. */
export const lastPart = (p: string) => p.split(isWindowsPath(p) ? /[\\/]/ : '/').filter(Boolean).at(-1) ?? p

const isWindowsPath = (p: string) => /^([A-Za-z]:|\\\\)/.test(p)

/** The folder above, or '' (the list of drives) above a drive, a network share and "/". */
export function parentOf(path: string) {
  const windows = isWindowsPath(path)
  const p = path.replace(windows ? /[\\/]+$/ : /\/+$/, '')
  if (windows && /^\\\\[^\\/]*([\\/][^\\/]*)?$/.test(p)) return ''
  const cut = Math.max(p.lastIndexOf('/'), windows ? p.lastIndexOf('\\') : -1)
  return cut < 0 ? '' : p.slice(0, cut) || '/'
}

/** One spelling for the same folder, as the server compares them: case counts on Linux only. */
function folderKey(path: string, os: OS) {
  const p = os === 'Windows' ? path.replaceAll('/', '\\') : path
  const trimmed = p.replace(os === 'Windows' ? /\\+$/ : /\/+$/, '') || p
  return os === 'Windows' || os === 'MacOS' ? trimmed.toLowerCase() : trimmed
}

/** Problems between two folders: they may be gone once the list changes. The others are about the folder itself. */
const aboutTwo: Problem['reason'][] = ['InsideMusicFolder', 'ContainsMusicFolder', 'Repeated']

/** How long after the last key the folder in the field is listed. */
const typingPause = 250

/** How often the folder list is asked for again while the server is away. */
const retryAway = 3000

const isUnreachable = (e: unknown) => e instanceof APIError && e.status === 0
const text = (e: unknown) => (e ? (e instanceof Error ? e.message : 'Something went wrong.') : undefined)

interface Picked { path: string; names: Names; problem?: Problem; combineWith?: string[] }

/**
 * The state of the wizard that adds music, the same in the dialog and in the first setup. Add only puts a folder on
 * the list. `done` adds them all with one call, and `onAdded` runs once they are in Coral.
 * `setup`: the first setup shows "Can’t reach Coral" while `down`, and calls `back` when the server answers again.
 */
export function useAddMusic(onAdded: () => void, { setup = false } = {}) {
  const [path, setPath] = useState('')
  const [listed, setListed] = useState('')
  const [names, setNames] = useState<Names>('FolderName')
  const [picked, setPicked] = useState<Picked[]>([])
  const [message, setMessage] = useState<string>()
  const [busy, setBusy] = useState(false)
  // How often Done came back with problems: each time the list shows the first one.
  const [refused, setRefused] = useState(0)
  // Setup: Done got no answer, so Coral may have the folders. `back` finds out.
  const [lost, setLost] = useState(false)

  const inCoral = useQuery({ queryKey: keys.musicFolders, queryFn: loadMusicFolders })
  const os = useQuery({ queryKey: keys.systemInfo, queryFn: loadSystemInfo }).data?.os
  const dirs = useQuery({
    queryKey: keys.directories(listed),
    queryFn: ({ signal }) => get(listed
      ? api.GET('/api/Onboarding/list-directories', { params: { query: { path: listed } }, signal })
      : api.GET('/api/Onboarding/root-directories', { signal })),
    placeholderData: keepPreviousData,
    // The server was away: the list comes when it is back.
    refetchInterval: (q) => isUnreachable(q.state.error) ? retryAway : false,
    staleTime: 0,
    gcTime: 0,
  })
  // The server stops a count that nobody asks about for 10 seconds.
  const counts = useQueries({
    queries: picked.map((f) => ({
      queryKey: keys.folderCount(f.path),
      queryFn: () => get(api.GET('/api/music-folders/count', { params: { query: { path: f.path } } })),
      enabled: !busy && !lost,
      refetchInterval: (q: { state: { data?: Schemas['FolderCount']; error: Error | null } }) =>
        q.state.data?.done || (q.state.error && !isUnreachable(q.state.error)) ? false as const : 1000,
      gcTime: 0,
    })),
  })

  const at = typedPath(path)
  useEffect(() => {
    if (at === listed) return
    const t = setTimeout(() => setListed(at), typingPause)
    return () => clearTimeout(t)
  }, [at, listed])

  const has = (list: { path: string }[] | undefined, p: string) => !!list?.some((f) => folderKey(f.path, os) === folderKey(p, os))
  const known = !at ? null : has(inCoral.data, at) ? 'In Coral' as const : has(picked, at) ? 'Added' as const : null

  /** The list changed: a problem between two folders may be gone. */
  const change = (list: Picked[]) => {
    setMessage(undefined)
    setPicked(list.map((f) => f.problem && aboutTwo.includes(f.problem.reason) ? { ...f, problem: undefined } : f))
  }
  /** A click in the folder list: shown at once. */
  const go = (p: string) => { setPath(p); setListed(p) }
  const add = () => {
    if (busy || !at || known) return
    change([...picked, { path: at, names }])
    go('')
    setNames('FolderName')
  }
  const remove = (p: string) => { if (!busy) change(picked.filter((f) => f.path !== p)) }

  const combine = (p: string) => {
    if (!busy) setPicked(picked.map((f) => f.path === p ? { ...f, problem: undefined, combineWith: f.problem?.folders ?? undefined } : f))
  }

  /** With no answer from Done: whether Coral has the folders all the same. */
  const arrived = async () => {
    const now = await loadMusicFolders()
    if (!picked.every((f) => has(now, f.path))) return false
    foldersAdded(now)
    onAdded()
    return true
  }

  const done = async () => {
    if (busy || !picked.length) return
    setBusy(true)
    setMessage(undefined)
    try {
      const { folders } = await get(api.POST('/api/music-folders/batch', { body: { folders: picked.map((f) => ({ path: f.path, albumsWithoutName: f.names, combineWith: f.combineWith })) } }))
      foldersAdded(folders)
      // Busy until the wizard is gone: setup's page stays until the app has loaded.
      return onAdded()
    } catch (e) {
      const problems = (e instanceof APIError && Array.isArray(e.data) ? e.data : []) as Problem[]
      if (isUnreachable(e) && setup) setLost(true)
      else if (isUnreachable(e)) {
        if (await arrived().catch(() => false)) return
        setMessage(unreachableMessage)
      } else if (problems.length) {
        setPicked(picked.map((f) => ({ ...f, problem: problems.find((p) => p.path === f.path) })))
        setRefused((n) => n + 1)
      } else setMessage(text(e))
    }
    setBusy(false)
  }

  const down = lost || [inCoral.error, dirs.error, ...counts.map((c) => c.error)].some(isUnreachable)
  const back = async () => {
    if (inCoral.error) void inCoral.refetch()
    if (dirs.error) void dirs.refetch()
    if (!lost) return
    try {
      await arrived()
    } catch (e) {
      if (isUnreachable(e)) return
      console.warn('[add music] folders', e)
    }
    setLost(false)
  }

  return {
    path, setPath, go, names, setNames, add, remove, combine, known, message, busy, refused, done, down, back,
    /** A folder is in the field and not on the list yet: Add is the next step. */
    picking: !!at && !known,
    picked: picked.map((f, i): PickedFolder => {
      const count = counts[i].data
      const failed = counts[i].error
      return {
        path: f.path, names: f.names, tracks: count?.found ?? 0, counted: !!count?.done,
        error: f.problem?.message ?? count?.error ?? (isUnreachable(failed) ? undefined : text(failed)),
        canCombine: !!f.problem?.folders, combineWith: f.combineWith,
      }
    }),
    dirs: dirs.error ? undefined : dirs.data,
    dirsError: text(dirs.error),
    /** The folder above the one in the field; null at the top. */
    up: at ? parentOf(at) : null,
  }
}

export type AddMusic = ReturnType<typeof useAddMusic>
