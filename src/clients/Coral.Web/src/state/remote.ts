import { atom, getDefaultStore } from 'jotai'
import type { RemoteClock } from '../player/mediaSessionMapping'
import type { PlaybackCommand, PlaybackDevice } from '../remote/types'

/** Play on: who's playing, from the playback hub. */

/** The user's devices that can play, online, last used first. */
export const devicesAtom = atom<PlaybackDevice[]>([])
/** This browser profile's device id. */
export const meAtom = atom<string | null>(null)
/**
 * Another device (or another tab of this browser) is the player: the player bar and lists mirror its pushed state, and
 * the controls send it commands.
 */
export const remoteAtom = atom(false)
/** The device playing elsewhere, for the strip and the Play on button. Null while this browser plays. */
export const playingOnAtom = atom<PlaybackDevice | null>(null)
/** The device that was playing and went offline (after the server's 20 s grace): the neutral strip with Play here. */
export const wentOfflineAtom = atom<PlaybackDevice | null>(null)
/** The device a transfer is waiting on: its menu row shows a spinner until it reports. */
export const transferringAtom = atom<string | null>(null)
/** Bumped when a transfer fails: an open Play on menu closes before the banner shows. */
export const transferFailedAtom = atom(0)
/**
 * The remote player's reported position, for the OS media controls, while this tab controls another player (another
 * device, or another tab of this browser). Null otherwise.
 */
export const remoteClockAtom = atom<RemoteClock | null>(null)
/** The hub has answered (or failed) once since sign-in: until then a missing track may still be on its way. */
export const playerKnownAtom = atom(false)

/**
 * The hub registers how commands go out; the engine sends through it while remote. `here`: a command that starts
 * playback does it in this tab when the server has no player online (the player closed), as if it was clicked here.
 */
let sender: ((c: PlaybackCommand, here?: () => void) => void) | null = null
export function setCommandSender(s: typeof sender) { sender = s }
export const isRemote = () => getDefaultStore().get(remoteAtom)
export function sendCommand(c: PlaybackCommand, here?: () => void) { sender?.(c, here) }
