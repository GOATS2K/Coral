import { atom, getDefaultStore } from 'jotai'
import type { PlaylistSummary, Schemas, Track } from '../api/client'

/** One row of quick search (Ctrl+K / ⌘K). The top result is marked, so its second line names its kind. */
export type QuickItem =
  | { kind: 'track'; track: Track; top?: boolean }
  | { kind: 'album'; album: Schemas['SimpleAlbumDto']; top?: boolean }
  | { kind: 'artist'; artist: Schemas['SimpleArtistDto']; top?: boolean }
  | { kind: 'playlist'; playlist: PlaylistSummary }

export interface QuickView {
  text: string
  items: QuickItem[]
  /** The highlighted row: an index into items, or items.length for "Show all results". */
  selected: number
  loading?: boolean
  none?: boolean
  error?: string
}

/** DESIGN STAGE: the panel draws this view. Keys, search and picking come after approval. */
export const quickSearchViewAtom = atom<QuickView | null>(null)

/** Design stage: draws a state from the browser console or a Playwright eval. */
export const showQuickSearch = (v: QuickView | null) => getDefaultStore().set(quickSearchViewAtom, v)
