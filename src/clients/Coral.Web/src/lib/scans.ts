import { atom, getDefaultStore, useAtomValue } from 'jotai'
import { useEffect, useLayoutEffect } from 'react'
import type { Schemas } from '../api/client'
import { shownScan, useFolderScans } from './folders'
import type { LibraryListener, ScanMoved } from './libraryHub'

/**
 * Home's scan card: how far the server is with reading the music folders, as Desktop's (LibraryScans.cs). Only scans of
 * a whole folder count, not the few files the file watcher picks up. A folder that is done stays in the numbers until
 * the last one is. A first scan shows from the moment it is queued; a rescan only once it found files to read.
 */
export interface ScanCardState { line: string; /** null until the files are counted. */ fraction: number | null }

/** Null shows no card. */
export const scanCardAtom = atom<ScanCardState | null>(null)

type Scan = Omit<ScanMoved, 'batchesSaved'>

/** The scans the hub told of. */
const scans = new Map<string, Scan>()
/** Scans only Home's last folder read listed: each read replaces them all. */
let fromFolders: Scan[] = []
/** Scans the hub said ended: a folder read from just before the end doesn't bring them back. */
const ended = new Set<string>()
/** A folder's scan waits for the GPU answer: no hub event tells of it, Home's folder reads do. */
let held = false
let hiding: ReturnType<typeof setTimeout> | undefined

/** How long the card stays after a folder, so it doesn't go and come back when the next folder starts. */
const linger = 1000

const shows = (s: Scan) => !s.fromFileWatcher && !s.indexingDone && (s.trigger === 'LibraryAdded' || s.filesFound > 0 || s.expectedTracks > 0)

const n = (v: number) => v.toLocaleString('en-GB')
const sum = (list: Scan[], of: (s: Scan) => number) => list.reduce((total, s) => total + of(s), 0)

function update() {
  const store = getDefaultStore()
  const all = [...scans.values(), ...fromFolders.filter((s) => !scans.has(s.requestId))]
  clearTimeout(hiding)
  // Counted, with nothing new: no card for it.
  if (!held && !all.some((s) => !s.indexingDone && !(s.counted && !s.expectedTracks))) {
    hiding = setTimeout(clearScans, linger)
    if (!store.get(scanCardAtom)) return
  }
  const total = sum(all, (s) => s.expectedTracks)
  const done = Math.min(total, sum(all, (s) => s.tracksAdded + s.tracksUpdated))
  const found = sum(all.filter((s) => !s.counted), (s) => s.filesFound)
  const listing = all.some((s) => !s.counted && !s.indexingDone && s.phase !== 'Waiting')
  const waiting = held || all.some((s) => !s.indexingDone && s.phase === 'Waiting')
  store.set(scanCardAtom, {
    line: total ? `Scanning · ${n(done)} of ${n(total)} tracks`
      : found ? `Scanning · ${n(found)} files found`
        : waiting && !listing ? 'Waiting to scan' : 'Scanning',
    fraction: total ? done / total : null,
  })
}

/** What the hub tells of the scans. */
export const scanListener: LibraryListener = {
  running: (list) => {
    scans.clear()
    for (const s of list.filter(shows)) scans.set(s.requestId, s)
    update()
  },
  progress: (scan) => {
    // One event for each analysed track comes after the last track is in: nothing for the card.
    const known = scans.get(scan.requestId)
    if (known ? known.indexingDone : !shows(scan)) return
    scans.set(scan.requestId, scan)
    update()
  },
  ended: (requestId) => {
    ended.add(requestId)
    fromFolders = fromFolders.filter((s) => s.requestId !== requestId)
    const scan = scans.get(requestId)
    if (scan) scans.set(requestId, { ...scan, indexingDone: true })
    update()
  },
}

/** The folders as Home read them: the held scans, and those the hub hasn't told of yet. The hub's news wins. */
function readFolders(folders: Schemas['MusicFolderDto'][]) {
  held = folders.some((f) => f.scanHeld)
  fromFolders = folders.map(shownScan).filter((s) => s !== null)
    .map((s) => ({ ...s, counted: s.phase === 'Reading' || s.phase === 'Analysing', indexingDone: s.phase === 'Analysing', fromFileWatcher: s.trigger === 'FileSystemEvent' }))
    .filter((s) => !scans.has(s.requestId) && !ended.has(s.requestId) && shows(s))
  update()
}

/** Signed out, or every scan is done: no card. */
export function clearScans() {
  clearTimeout(hiding)
  scans.clear()
  fromFolders = []
  held = false
  getDefaultStore().set(scanCardAtom, null)
}

/**
 * The card for Home, and whether that is known yet. Admins also read the folders: they tell of a scan that waits for
 * the GPU answer.
 */
export function useScanCard(admin: boolean): { card: ScanCardState | null; ready: boolean } {
  const { folders: { data, error } } = useFolderScans(admin)
  useLayoutEffect(() => { if (data) readFolders(data) }, [data])
  // Home closes and reads no more folders: only the hub's news stays.
  useEffect(() => () => readFolders([]), [])
  return { card: useAtomValue(scanCardAtom), ready: !admin || !!data || !!error }
}
