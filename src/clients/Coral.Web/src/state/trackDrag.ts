import { atom } from 'jotai'
import type { Track } from '../api/client'

/** Tracks dragged to a playlist: what is in the hand, the playlist that would get it, and whether the rail's list is open. */
export interface TrackDrag { tracks: Track[]; over?: string; list?: boolean }
export const trackDragAtom = atom<TrackDrag | null>(null)
