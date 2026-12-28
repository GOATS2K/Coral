import { atom, getDefaultStore } from 'jotai'
import type { DragEvent } from 'react'
import { flushSync } from 'react-dom'
import type { Track } from '../api/client'

/**
 * Tracks dragged to a playlist: what is in the hand, the sidebar row (its link) under it, whether the rail's list is
 * open, the playlist whose rows they are with the pressed row's place there, and the place in the open playlist's list.
 */
export interface TrackDrag { tracks: Track[]; over?: string; list?: boolean; from?: string; row?: number; place?: number }
export const trackDragAtom = atom<TrackDrag | null>(null)
/** The row of this playlist that is being moved. */
export const movingRowAtom = atom((get) => {
  const d = get(trackDragAtom)
  return d?.row === undefined ? '' : `${d.from}:${d.row}`
})
const store = getDefaultStore()

/** Where the button went down: a drag names its row, and its row alone. */
let press: PointerEvent | undefined

/**
 * A row or the player bar's track starts to move. Touch and a tune's time field start nothing. `keep`: the row has a
 * drag of its own for its order, which goes on.
 */
export function startTrackDrag(e: DragEvent, tracks: Track[], keep = false) {
  if (press?.pointerType === 'touch' || (press?.target as Element | null)?.closest('.tl-time')) {
    if (!keep) e.preventDefault()
    return
  }
  // A title or a cover is a link: without its address no other place takes it. Firefox drags nothing without data.
  e.dataTransfer.clearData()
  e.dataTransfer.setData('application/x-coral-tracks', '1')
  e.dataTransfer.effectAllowed = 'copyMove'
  // The browser takes the picture now, so it has to be on the page
  flushSync(() => store.set(trackDragAtom, { tracks }))
  const image = document.querySelector('.drag-image')
  if (image) e.dataTransfer.setDragImage(image, 0, 0)
}

const edge = 40
/** Near the top or bottom of the playlists they scroll. Chromium does it as well, Firefox doesn't. */
export function scrollNearEdge(e: DragEvent, el: Element = e.currentTarget) {
  if (!store.get(trackDragAtom)) return
  const { top, bottom } = el.getBoundingClientRect()
  el.scrollTop += Math.min(0, e.clientY - top - edge) / 2 + Math.max(0, e.clientY - bottom + edge) / 2
}

if (typeof document !== 'undefined') {
  const end = () => store.set(trackDragAtom, null)
  document.addEventListener('dragend', end)
  // A row that left the page during its drag sends no dragend
  document.addEventListener('pointerdown', (e) => { press = e; end() }, true)
}
