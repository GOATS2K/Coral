import { atom } from 'jotai'
import { atomWithStorage } from 'jotai/utils'
import type { SimpleAlbum } from '../api/client'

/** PROTOTYPE: links live in this browser. The real ones belong to the server, with a link that can't be guessed. */
export interface Share { downloads: boolean; days: number | null; createdAt: number }

export const sharesAtom = atomWithStorage<Record<string, Share>>('coral.prototype.shares', {}, undefined, { getOnInit: true })

/** The album whose Share dialog is open. */
export const sharingAtom = atom<SimpleAlbum | null>(null)

export const hasEnded = (s: Share, now: number) => s.days !== null && now > s.createdAt + s.days * 86_400_000
