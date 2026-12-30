import { atom, getDefaultStore } from 'jotai'
import { atomWithStorage } from 'jotai/utils'
import type { SimpleAlbum } from '../api/client'
import { showToast } from './toast'

/** PROTOTYPE: links live in this browser. The real ones belong to the server, with a link that can't be guessed. */
export interface Share { downloads: boolean; days: number | null; createdAt: number }

export const sharesAtom = atomWithStorage<Record<string, Share>>('coral.prototype.shares', {}, undefined, { getOnInit: true })

/** The album whose Share dialog is open. */
export const sharingAtom = atom<SimpleAlbum | null>(null)

/** When the link ends, or null when it never does. */
export const endOf = (s: Share) => s.days === null ? null : s.createdAt + s.days * 86_400_000

export const hasEnded = (s: Share, now: number) => (endOf(s) ?? Infinity) < now

/** The links that work now, the newest first. */
export const liveShares = (shares: Record<string, Share>, now: number) =>
  Object.entries(shares).filter(([, s]) => !hasEnded(s, now)).sort(([, a], [, b]) => b.createdAt - a.createdAt)

/** Copies the album's link and says so. False when the browser refused. */
export async function copyShareLink(album: SimpleAlbum) {
  try {
    await navigator.clipboard.writeText(`${location.origin}/share/${album.id}`)
  } catch (e) {
    console.warn('[share] copy', e)
    showToast({ text: 'Couldn’t copy the link.' })
    return false
  }
  showToast({ text: 'Link copied', artwork: album.artworks })
  return true
}

/** Undo brings the same link back. */
export function turnOffShare(album: SimpleAlbum) {
  const store = getDefaultStore()
  const { [album.id]: share, ...rest } = store.get(sharesAtom)
  store.set(sharesAtom, rest)
  showToast({ text: 'Link disabled', artwork: album.artworks, undo: () => store.set(sharesAtom, { ...store.get(sharesAtom), [album.id]: share }) })
}
