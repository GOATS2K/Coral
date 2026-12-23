import { atom, getDefaultStore } from 'jotai'
import type { Artwork } from '../api/client'
import { plural } from '../lib/format'
import type { TagFile } from '../ui/tagPattern'

/** DESIGN ONLY (task 463): what the tag editor shows. */
export type TagTab = 'tags' | 'rename' | 'names' | 'cover'
export type TagEditorRequest = {
  title: string
  artwork?: Artwork | null
  files: TagFile[]
  tab?: TagTab
  /** The pattern the Rename or From names tab starts with. */
  pattern?: string
  /** The patterns menu is open. */
  patternsOpen?: boolean
  /** A tag added in the Tags list (the design shows one). */
  added?: { key: string; value: string }
  /** Values typed in the Tags list (the design shows some). */
  edits?: Record<string, string>
  /** Tags whose value is only in Coral: tag → the file's own value. */
  coralOnly?: Record<string, string>
  /** Where changes go: into the files, or only in Coral. Remembered per user. */
  saveTo?: 'files' | 'coral'
  /** Files Coral can't write (read-only, a format it can't write safely). */
  unwritable?: number
  /** The tracks are one album, alone in their folder: the cover can be saved as an image there. */
  folderCover?: boolean
  /** After saving: the files that failed and why. */
  failed?: { name: string; reason: string; busy?: boolean }[]
}

export const tagEditorAtom = atom<TagEditorRequest | null>(null)
export function openTagEditor(r: TagEditorRequest | null) { getDefaultStore().set(tagEditorAtom, r) }


/** DESIGN ONLY (task 463): the track rows picked with Ctrl/⌘-click and Shift-click, by track id. */
export const selectedTracksAtom = atom<string[]>([])
export function selectTracks(ids: string[]) { getDefaultStore().set(selectedTracksAtom, ids) }

/** The toast after a save whose only unsaved files are in use: "Saved 11 files. 2 save when free." */
export function savedToast(saved: number, waiting: number) {
  return waiting === 0 ? `Saved ${plural(saved, 'file')}.` : `Saved ${plural(saved, 'file')}. ${waiting} save${waiting === 1 ? 's' : ''} when free.`
}
