import { atom, getDefaultStore } from 'jotai'
import type { ReactNode } from 'react'
import type { Artwork } from '../api/client'

export interface Toast {
  id: number
  text: string
  /** Quoted before text; only it truncates, and the line may wrap to two (the Play on one-track toast). */
  title?: string
  artwork?: Artwork | null
  undo?: () => void
  /** Play on banners: a glyph, a second line, an accent pill, and staying until acted on. */
  icon?: ReactNode
  detail?: string
  action?: { label: string; onClick: () => void }
  sticky?: boolean
  /** A bar under the text, from 0 to 1 (a save that runs). */
  progress?: number
  /** For dismissing a sticky banner by what it's about. */
  tag?: string
}

/** The one toast: a new one replaces the old. */
export const toastAtom = atom<Toast | null>(null)
let next = 1

export function showToast(t: Omit<Toast, 'id'>) {
  getDefaultStore().set(toastAtom, { ...t, id: next++ })
}

/** Drops the toast if it's the one with this tag (a sticky banner whose reason has gone). */
export function dismissToast(tag: string) {
  const store = getDefaultStore()
  if (store.get(toastAtom)?.tag === tag) store.set(toastAtom, null)
}
