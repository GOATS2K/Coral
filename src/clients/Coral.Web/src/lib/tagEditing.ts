import { atom, getDefaultStore } from 'jotai'
import { api, get, type Schemas } from '../api/client'
import { invalidateLibrary } from '../api/queries'
import { plural } from './format'
import { go } from './nav'
import { showToast } from '../state/toast'
import type { TagFile } from '../ui/tagPattern'

/** The tag editor's calls to the server: reading, saving, renaming, covers, undo and the user's settings. */

export type SaveTo = 'files' | 'folder' | 'coral'
export type FileResult = Schemas['FileResultDto']
export type SaveResult = Schemas['TagsSaveResultDto']

const target = (to: SaveTo): Schemas['SaveTarget'] => (to === 'coral' ? 'Coral' : to === 'folder' ? 'Folder' : 'Files')

/** One file as the editor works on it: the TagFile the panes draw, and what the server said about it. */
export function tagFile(t: Schemas['TrackTagsDto']): TagFile {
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
    writable: t.writable,
    appData: t.appData,
    counts,
  }
}

/** The tags of the tracks, in their order. */
export async function readTags(trackIds: string[]) {
  return (await get(api.POST('/api/tracks/tags/read', { body: { trackIds } }))).map(tagFile)
}

export async function loadSettings(): Promise<{ saveTo: 'files' | 'coral'; recentRename: string[]; recentNames: string[] }> {
  const s = await get(api.GET('/api/tracks/tags/settings'))
  return { saveTo: s.saveTo === 'Coral' ? 'coral' : 'files', recentRename: s.recentRenameTemplates, recentNames: s.recentNameTemplates }
}

export async function rememberNameTemplate(template: string) {
  const s = await get(api.GET('/api/tracks/tags/settings'))
  const recent = [template, ...s.recentNameTemplates.filter((t) => t !== template)].slice(0, 10)
  await api.PUT('/api/tracks/tags/settings', { body: { ...s, recentNameTemplates: recent } })
}

/** Whether "Folder" can be offered for a cover: the tracks are one album alone in its folder. */
export async function folderOffered(trackIds: string[]) {
  return (await get(api.POST('/api/tracks/cover/targets', { body: { trackIds } }))).folderOffered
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

export type RenamePreview = Schemas['RenamePreviewDto']
export type NamesPreview = Schemas['FromNamesPreviewDto']

/** Every file's new name, as the server will rename it: it also sees the files already in each folder. */
export async function previewRename(trackIds: string[], template: string) {
  return get(api.POST('/api/tracks/rename/preview', { body: { trackIds, template } }))
}

const cases = { keep: 'Keep', title: 'Title', sentence: 'Sentence', lower: 'Lower', upper: 'Upper' } as const

/** The tags the server reads out of each file name; its changes are what Save sends. */
export async function previewNames(trackIds: string[], template: string, swaps: { find: string; replace: string }[], to: keyof typeof cases) {
  return get(api.POST('/api/tracks/tags/from-names/preview', {
    body: { trackIds, template, replace: swaps.filter((s) => s.find), case: cases[to] },
  }))
}

export async function renameFiles(trackIds: string[], template: string) {
  return get(api.POST('/api/tracks/rename', { body: { trackIds, template } }))
}

/** A new cover (a picture), or none (null), for the tracks. */
export async function saveCover(trackIds: string[], picture: File | Blob | null, to: SaveTo) {
  if (!picture) return get(api.DELETE('/api/tracks/cover', { body: { trackIds, saveTo: target(to) } }))
  const form = new FormData()
  form.append('picture', picture)
  for (const id of trackIds) form.append('trackIds', id)
  form.append('saveTo', target(to))
  const response = await fetch('/api/tracks/cover', { method: 'PUT', body: form, credentials: 'include' })
  if (!response.ok) throw new Error(((await response.json().catch(() => null)) as { error?: string } | null)?.error ?? 'The cover could not be saved.')
  return (await response.json()) as SaveResult
}

/** The toast after a save, with Undo. Files that wait count as saved: Coral writes them when they are free. */
/** The save or rename that runs, and how far it is: "Saving · 38 of 200". */
export type Saving = { kind: Schemas['SaveKind']; done: number; total: number }
export const savingAtom = atom<Saving | null>(null)

export const savingText = (s: Saving) => `${s.kind === 'Rename' ? 'Renaming' : 'Saving'} · ${s.done} of ${s.total}`

/** Runs a save and asks the server how far it is, twice a second, until it is done. */
export async function withProgress<T>(kind: Schemas['SaveKind'], total: number, run: () => Promise<T>): Promise<T> {
  const store = getDefaultStore()
  store.set(savingAtom, { kind, done: 0, total })
  let running = true
  const poll = async () => {
    while (running) {
      await new Promise((r) => setTimeout(r, 500))
      const { data } = await api.GET('/api/tracks/tags/progress').catch(() => ({ data: undefined }))
      if (running && data) store.set(savingAtom, { kind: data.kind, done: data.done, total: data.total })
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

export function savedToast(result: SaveResult, kind: 'tags' | 'rename' | 'cover') {
  void invalidateLibrary()
  followAlbums(result)
  if (!result.saved) return
  const text = kind === 'rename' ? `Renamed ${plural(result.saved, 'file')}.` : kind === 'cover' ? 'Saved the cover.' : `Saved ${plural(result.saved, 'file')}.`
  showToast({ text, undo: result.canUndo ? () => void undoLast() : undefined })
}

export async function undoLast() {
  const result = await get(api.POST('/api/tracks/tags/undo'))
  void invalidateLibrary()
  followAlbums(result)
  // A file that couldn't be put back says why (in use, no access, changed since); Undo can be tried again
  const failed = result.results.find((r) => r.outcome === 'NotSaved')
  if (failed) showToast({ text: failed.reason ?? 'This file changed since.' })
}

/** The files a save could not write and why; files that wait are not among them. */
export const notSaved = (result: SaveResult) => result.results.filter((r) => r.outcome === 'NotSaved' && r.reason)
