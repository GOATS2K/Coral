import { atom, getDefaultStore } from 'jotai'
import type { Schemas } from '../api/client'
import { libraryChanged } from '../api/queries'

export type ArtistListItem = Schemas['ArtistListItemDto']
export type CoCredit = Schemas['ArtistCoCreditDto']

/** Artist name dialogs: Merge with… (pick), Merge N artists, and Make one artist (a suggestion, or Add a name… without one). */
export type MergeRequest =
  | { kind: 'pick'; artist?: { id: string; name: string } }
  | { kind: 'merge'; artists: ArtistListItem[] }
  | { kind: 'join'; suggestion?: CoCredit }

export const mergeRequestAtom = atom<MergeRequest | null>(null)

const store = getDefaultStore()
export const openMerge = (r: MergeRequest) => store.set(mergeRequestAtom, r)
/** After a merge, never-split rule, keep apart or undo: every library page and Manage artists refresh. Merged-away artists leave the cache. */
export const artistNamesChanged = (goneArtistIds: string[] = []) => void libraryChanged(goneArtistIds)
