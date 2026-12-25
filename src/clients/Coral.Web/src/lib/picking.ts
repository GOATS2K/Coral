import { getDefaultStore } from 'jotai'
import { createContext } from 'react'
import type { Track } from '../api/client'
import { selectedTracksAtom, selectTracks } from '../state/tagEditor'

/**
 * Picking rows, as on Finder and Explorer, on mouse layouts only (768 px and wider): Ctrl/⌘-click or Ctrl/⌘+Space
 * adds or removes a row, Shift-click picks the range from the last picked row, Esc clears. Picking never plays.
 * A list gives its tracks in order through PickList, so a Shift range knows what lies between.
 */
export const PickList = createContext<Track[] | null>(null)

let anchor: string | null = null

const wide = () => window.matchMedia('(min-width: 768px)').matches
const picked = () => getDefaultStore().get(selectedTracksAtom)

/** Handles a click that picks; returns true when it did (the row does nothing else). */
export function pickClick(e: { ctrlKey: boolean; metaKey: boolean; shiftKey: boolean }, track: Track, list: Track[] | null) {
  if (!wide()) return false
  if (e.shiftKey && list) {
    const from = list.findIndex((t) => t.id === (anchor ?? track.id))
    const to = list.findIndex((t) => t.id === track.id)
    if (from < 0 || to < 0) return false
    const [a, b] = from < to ? [from, to] : [to, from]
    selectTracks(list.slice(a, b + 1).map((t) => t.id))
    return true
  }
  if (e.ctrlKey || e.metaKey) {
    const now = picked()
    selectTracks(now.includes(track.id) ? now.filter((id) => id !== track.id) : [...now, track.id])
    anchor = track.id
    return true
  }
  clearPick()
  return false
}

export function clearPick() {
  if (picked().length) selectTracks([])
  anchor = null
}

/** The picked tracks of a list, in its order. */
export function pickedOf(list: Track[] | null) {
  const ids = picked()
  return (list ?? []).filter((t) => ids.includes(t.id))
}

/** Whether a right-click on this row opens the pick's menu: it is one of two or more picked rows. */
export function inPick(track: Track) {
  const ids = picked()
  return ids.length > 1 && ids.includes(track.id)
}

if (typeof document !== 'undefined') {
  document.addEventListener('keydown', (e) => { if (e.key === 'Escape') clearPick() })
}
