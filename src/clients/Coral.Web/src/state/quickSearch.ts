import { atom } from 'jotai'
import type { PlaylistSummary, Schemas, Track } from '../api/client'

/** One row of quick search (Ctrl+K / ⌘K). The top result is marked, so its second line names its kind. */
export type QuickItem =
  | { kind: 'track'; track: Track; top?: boolean }
  | { kind: 'album'; album: Schemas['SimpleAlbumDto']; top?: boolean }
  | { kind: 'artist'; artist: Schemas['SimpleArtistDto']; top?: boolean }
  | { kind: 'playlist'; playlist: PlaylistSummary }

/** What the panel draws. */
export interface QuickView {
  text: string
  items: QuickItem[]
  /** The highlighted row: an index into items, or items.length for "Show all results". */
  selected: number
  loading?: boolean
  /** The text that had no results. */
  none?: string
  error?: string
}

/** Quick search is open. */
export const quickSearchOpenAtom = atom(false)

export const isMac = /Mac|iPhone|iPad/.test(navigator.platform || navigator.userAgent)

/** The quick search keys as the hint names them: ⌘K on macOS, Ctrl K elsewhere. */
export const quickSearchKeys = isMac ? '⌘K' : 'Ctrl K'
