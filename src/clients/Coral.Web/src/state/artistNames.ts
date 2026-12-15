import { atom, getDefaultStore } from 'jotai'
import type { Schemas } from '../api/client'

export type ArtistListItem = Schemas['ArtistListItemDto']
export type CoCredit = Schemas['ArtistCoCreditDto']

/** Artist name dialogs: Merge with… (pick), Merge N artists, and Make one artist (a suggestion, or Add a name… without one). */
export type MergeRequest =
  | { kind: 'pick'; artist?: { id: string; name: string } }
  | { kind: 'merge'; artists: ArtistListItem[] }
  | { kind: 'join'; suggestion?: CoCredit }

export const mergeRequestAtom = atom<MergeRequest | null>(null)

/** Bumped after a merge, never-split rule, keep apart or undo, so Settings and the artist list reload. */
export const artistNamesVersionAtom = atom(0)

const store = getDefaultStore()
export const openMerge = (r: MergeRequest) => store.set(mergeRequestAtom, r)
export const artistNamesChanged = () => store.set(artistNamesVersionAtom, (v) => v + 1)
