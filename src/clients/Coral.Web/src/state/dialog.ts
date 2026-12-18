import { atom, getDefaultStore } from 'jotai'
import type { PlaylistSummary, Track } from '../api/client'

/** The playlist dialogs, opened from pages and from menus. */
export type DialogRequest =
  | { kind: 'new'; tracks?: () => Promise<Track[]>; openAfter?: boolean }
  | { kind: 'rename'; playlist: Pick<PlaylistSummary, 'id' | 'name' | 'artworks'> }
  | { kind: 'delete'; playlist: Pick<PlaylistSummary, 'id' | 'name' | 'artworks'> }

export const dialogAtom = atom<DialogRequest | null>(null)

/** Track details (key, BPM and mood), opened from a track's menu. */
export const trackDetailsAtom = atom<Track | null>(null)

export function openTrackDetails(t: Track) {
  getDefaultStore().set(trackDetailsAtom, t)
}

export function openDialog(d: DialogRequest) {
  getDefaultStore().set(dialogAtom, d)
}
