import { atom, getDefaultStore } from 'jotai'
import { api, get, type Schemas } from '../api/client'
import { invalidateLibrary } from '../api/queries'
import { plural } from './format'
import { go } from './nav'
import { showToast } from '../state/toast'
import type { TagFile } from '../ui/tagPattern'

/** The tag editor's calls to the server: reading, saving, undo and the user's settings. */

/** Folder is for a cover only: an image next to the files. */
export type SaveTo = 'files' | 'folder' | 'coral'
export type FileResult = Schemas['FileResultDto']
export type SaveResult = Schemas['TagsSaveResultDto']

const target = (to: SaveTo): Schemas['SaveTarget'] => (to === 'coral' ? 'Coral' : 'Files')

/** One file as the editor works on it: the TagFile the panes draw, and what the server said about it. */
function tagFile(t: Schemas['TrackTagsDto']): TagFile {
  const tags: Record<string, string> = {}
  const counts: Record<string, number> = {}
  for (const tag of t.tags) {
    if (tag.value != null) tags[tag.key] = tag.value
    if (tag.count > 1) counts[tag.key] = tag.count
  }
  return {
    path: t.folder ? `${t.folder}/${t.fileName}` : t.fileName,
    tags,
    id: t.trackId,
    stamp: t.stamp,
    appData: t.appData,
    counts,
  }
}

/** The tags of the tracks, in their order. */
export async function readTags(trackIds: string[]) {
  return (await get(api.POST('/api/tracks/tags/read', { body: { trackIds } }))).map(tagFile)
}

/**
 * The changes with each file's stamp as it is now, when the file still has the tags the editor shows: Coral writes a
 * cover into a file while the editor is open (a cover save, its Undo, a waiting write). When another app changed the
 * tags the old stamp stays, and the server refuses the file.
 */
export async function withFreshStamps(changes: TrackChanges[], files: TagFile[]): Promise<TrackChanges[]> {
  const now = new Map((await readTags(changes.map((c) => c.trackId))).map((f) => [f.id, f]))
  return changes.map((c) => {
    const shown = files.find((f) => f.id === c.trackId)?.tags ?? {}
    const fresh = now.get(c.trackId)
    const same = fresh && [...new Set([...Object.keys(shown), ...Object.keys(fresh.tags)])].every((k) => shown[k] === fresh.tags[k])
    return same ? { ...c, stamp: fresh.stamp } : c
  })
}

export async function loadSettings(): Promise<{ saveTo: 'files' | 'coral'; recentNames: string[] }> {
  const s = await get(api.GET('/api/tracks/tags/settings'))
  return { saveTo: s.saveTo === 'Coral' ? 'coral' : 'files', recentNames: s.recentNameTemplates }
}

export async function rememberNameTemplate(template: string) {
  const s = await get(api.GET('/api/tracks/tags/settings'))
  const recent = [template, ...s.recentNameTemplates.filter((t) => t !== template)].slice(0, 10)
  await api.PUT('/api/tracks/tags/settings', { body: { ...s, recentNameTemplates: recent } })
}

/** The guests and remixers Coral reads from an artist and a title, as the scan will. Cached per pair. */
const credits = new Map<string, Promise<Schemas['CreditDto'][]>>()
export function readCredits(artist: string, title: string) {
  const key = `${artist}\u0000${title}`
  let found = credits.get(key)
  if (!found) {
    found = get(api.POST('/api/tracks/tags/credits/preview', { body: { artist, title } })).catch(() => [])
    credits.set(key, found)
  }
  return found
}

/** Changes per track: a tag set to "" or null is removed. */
export type TrackChanges = { trackId: string; tags: Record<string, string | null>; stamp?: string }

/** remember false: "Save in Coral" in the not-saved dialog, which doesn't change where the next save goes. */
export async function saveTags(changes: TrackChanges[], to: 'files' | 'coral', remember = true) {
  return get(api.PATCH('/api/tracks/tags', { body: { tracks: changes, saveTo: target(to), remember } }))
}

/** Tag to filename: tracks with their files' new names. */
export type NewName = Schemas['TrackNameDto']
/** What the server says about new names, by track: a name another file has, or one that can't be used. */
export type NameCheck = Schemas['NamesCheckDto']

export const checkNames = (tracks: NewName[]) => get(api.POST('/api/tracks/names/check', { body: { tracks } }))
export const renameFiles = (tracks: NewName[]) => get(api.PATCH('/api/tracks/names', { body: { tracks } }))

/** Whether "Folder" can be offered for an album's cover: the album is alone in its folder. */
export const folderOffered = async (albumId: string) =>
  (await get(api.GET('/api/albums/{albumId}/cover', { params: { path: { albumId } } }))).folder

const coverTargets: Record<SaveTo, Schemas['CoverTarget']> = { files: 'Files', folder: 'Folder', coral: 'Coral' }

/** A new cover (a picture), or none (null), for the whole album. failed: "Save in Coral" for files the first save could not write. */
export function saveCover(albumId: string, picture: Blob | null, to: SaveTo, failed?: { trackIds: string[]; saveId?: string | null }): Promise<SaveResult> {
  const form = new FormData()
  form.set('SaveTo', coverTargets[to])
  if (picture) form.set('Picture', picture, 'cover')
  failed?.trackIds.forEach((id) => form.append('TrackIds', id))
  if (failed?.saveId) form.set('SaveId', failed.saveId)
  return get(api.PUT('/api/albums/{albumId}/cover', { params: { path: { albumId } }, body: {}, bodySerializer: () => form }))
}

/** The save that runs, and how far it is: "Saving · 38 of 200". */
export type Saving = { done: number; total: number }
export const savingAtom = atom<Saving | null>(null)

export const savingText = (s: Saving) => `Saving · ${s.done} of ${s.total}`

/** Runs a save and asks the server how far it is, twice a second, until it is done. */
export async function withProgress<T>(total: number, run: () => Promise<T>): Promise<T> {
  const store = getDefaultStore()
  store.set(savingAtom, { done: 0, total })
  let running = true
  const poll = async () => {
    while (running) {
      await new Promise((r) => setTimeout(r, 500))
      const { data } = await api.GET('/api/tracks/tags/progress').catch(() => ({ data: undefined }))
      if (running && data) store.set(savingAtom, { done: data.done, total: data.total })
    }
  }
  void poll()
  try {
    return await run()
  } finally {
    running = false
    store.set(savingAtom, null)
  }
}

/** The album page of an album the save emptied goes to the album its tracks are on now. */
function followAlbums(result: SaveResult) {
  const at = /^\/albums\/([^/]+)$/.exec(window.location.pathname)?.[1]
  const move = at && result.albumMoves?.find((m) => m.from === at)
  if (move) go(`/albums/${move.to}`)
}

/** The toast after a save, with Undo. Files that wait count as saved: Coral writes them when they are free. */
export function savedToast(result: SaveResult, kind: 'tags' | 'cover' | 'names' = 'tags') {
  void invalidateLibrary()
  followAlbums(result)
  if (!result.saved) return
  showToast({ text: kind === 'cover' ? 'Saved the cover.' : `${kind === 'names' ? 'Renamed' : 'Saved'} ${plural(result.saved, 'file')}.`, undo: result.canUndo ? () => void undoLast() : undefined })
}

async function undoLast() {
  const result = await get(api.POST('/api/tracks/tags/undo')).catch((e: unknown) => {
    showToast({ text: errorText(e, 'Coral could not undo the change.') })
    return null
  })
  if (!result) return
  void invalidateLibrary()
  followAlbums(result)
  // A file that couldn't be put back says why (in use, no access, changed since); Undo can be tried again
  const failed = result.results.find((r) => r.outcome === 'NotSaved')
  if (failed) showToast({ text: failed.reason ?? 'This file changed since.' })
}

/** What the server says went wrong, or the fallback when it said nothing. */
export const errorText = (e: unknown, fallback: string) => (e instanceof Error && e.message ? e.message : fallback)

/** The files a save could not write and why; files that wait are not among them. */
export const notSaved = (result: SaveResult) => result.results.filter((r) => r.outcome === 'NotSaved' && r.reason)
