import { atom, getDefaultStore } from 'jotai'
import type { Artwork } from '../api/client'

export interface Toast {
  id: number
  text: string
  artwork?: Artwork | null
  undo?: () => void
}

/** The one toast (Round W4): a new one replaces the old. */
export const toastAtom = atom<Toast | null>(null)
let next = 1

export function showToast(t: Omit<Toast, 'id'>) {
  getDefaultStore().set(toastAtom, { ...t, id: next++ })
}
