import { atom, getDefaultStore } from 'jotai'
import type { Artwork } from '../api/client'
import type { FileResult } from '../lib/tagEditing'
import type { TagFile } from '../ui/tagPattern'

/** What the tag editor opens with (admins). */
export type TagTab = 'tags' | 'rename' | 'names' | 'cover'
export type TagEditorRequest = {
  title: string
  artwork?: Artwork | null
  files: TagFile[]
  tab?: TagTab
  /** The template the Tag to filename or Filename to tag tab starts with. */
  pattern?: string
  /** The templates menu is open. */
  patternsOpen?: boolean
  /** Values typed in the Tags list, for a test or a screenshot. */
  edits?: Record<string, string>
  /** Where changes go: into the files, or only in Coral. Remembered per user on the server. */
  saveTo?: 'files' | 'coral'
  /** The tracks are one album, alone in their folder: the cover can be saved as an image there. */
  folderCover?: boolean
  /** The user's own recent templates, newest first. */
  recentRename?: string[]
  recentNames?: string[]
}

/**
 * After a save, the files that could not be saved (read-only, a type Coral can't write, a drive that is gone), each
 * with "Save in Coral". A file that is playing or in use is never among them: it counts as saved.
 */
export type NotSaved = {
  results: FileResult[]
  saved: number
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
