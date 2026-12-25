import { atom, getDefaultStore } from 'jotai'
import type { Artwork } from '../api/client'
import type { FileResult } from '../lib/tagEditing'
import type { TagFile } from '../ui/tagPattern'

/** What the tag editor opens with (admins). */
export type TagEditorRequest = {
  title: string
  artwork?: Artwork | null
  /** The album the files are from, whose cover can be changed; none when they are from several. */
  albumId?: string
  files: TagFile[]
  /** Where changes go: into the files, or only in Coral. Remembered per user on the server. */
  saveTo?: 'files' | 'coral'
  /** Design only: what the server's check of the new names will say. The build takes this out. */
  nameCheck?: NameCheck
}

/** What the server says about new file names, by track: a name another file has, or one that can't be used. */
export type NameCheck = { problems: Record<string, 'Taken' | 'Reserved' | 'TooLong'>; cueFiles?: boolean }

/**
 * After a save, the files that could not be saved (read-only, a type Coral can't write, a drive that is gone), each
 * with "Save in Coral". A file that is playing or in use is never among them: it counts as saved.
 */
export type NotSaved = {
  results: FileResult[]
  saved: number
  /** The files kept their names after Tag to filename */
  renamed?: boolean
  /** Saves the change of these tracks only in Coral. */
  saveInCoral: (trackIds: string[]) => Promise<void>
}

export const tagEditorAtom = atom<TagEditorRequest | null>(null)
export function openTagEditor(r: TagEditorRequest | null) { getDefaultStore().set(tagEditorAtom, r) }

export const notSavedAtom = atom<NotSaved | null>(null)
export function showNotSaved(n: NotSaved | null) { getDefaultStore().set(notSavedAtom, n) }

/** The track rows picked with Ctrl/⌘-click and Shift-click, by track id. */
export const selectedTracksAtom = atom<string[]>([])
export function selectTracks(ids: string[]) { getDefaultStore().set(selectedTracksAtom, ids) }
