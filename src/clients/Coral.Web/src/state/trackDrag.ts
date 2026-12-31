import { atom, getDefaultStore } from 'jotai'
import type { DragEvent } from 'react'
import { flushSync } from 'react-dom'
import type { Track } from '../api/client'

/**
 * Tracks dragged to a playlist: what is in the hand, the sidebar row (its link) under it,
 * the playlist whose rows they are with the pressed row's entry there, and the place in the open playlist's list.
 */
export interface TrackDrag { tracks: Track[]; over?: string; from?: string; entry?: string; place?: number }
export const trackDragAtom = atom<TrackDrag | null>(null)
/** The entry of the open playlist that is dragged. */
export const movingEntryAtom = atom((get) => get(trackDragAtom)?.entry)
const store = getDefaultStore()

/** Where the button went down: a drag names its row, and its row alone. */
let press: PointerEvent | undefined
/** That press ended the edit of a tune's start time. The field is gone by the time of the click. */
let endedEdit = false

/** What has an action of its own in a row. A click on the rest plays it. */
export const rowControls = 'a, input, .handle, button:not(.play, .thumb)'
/** Whether the press before a click lets it play the row. Chromium gives the row a click that began in a field and ended beside it. */
export const pressPlays = () => !endedEdit && !(press?.target as Element | null)?.closest(rowControls)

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
  document.addEventListener('pointerdown', (e) => {
    press = e
    endedEdit = !!document.activeElement?.matches('input.tl-time')
    end()
  }, true)
}
