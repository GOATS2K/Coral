import { DeviceGlyph } from '../ui/icons'
import { device as thisBrowser } from '../lib/device'
import { dismissToast, showToast } from '../state/toast'
import type { PlaybackDevice, PlaybackProblem, TransferFailure } from './types'

/** W8 banners: the W4 toast as two lines with the device's kind glyph (copy final in 782854f). */

type D = Pick<PlaybackDevice, 'name' | 'kind'> | undefined
const icon = (d: D) => <DeviceGlyph kind={d?.kind ?? 'Desktop'} size={20} />
const nameOf = (d: D) => d?.name ?? 'the other device'

export function failureToast(d: D, reason: TransferFailure) {
  if (reason === 'NeedsUserGesture') {
    // The browser that refused names itself: the target device's name.
    return showToast({ icon: icon(d), text: `Couldn’t play on ${d?.name ?? thisBrowser.name}`, detail: 'Click in the Coral tab there, then try again.' })
  }
  showToast({ icon: icon(d), text: `Couldn’t play on ${nameOf(d)}`, detail: 'It didn’t respond. Check that Coral is open there.' })
}

let lastProblem: { device: string; at: number } | null = null
export function problemToast(d: D & { id?: string }, p: PlaybackProblem) {
  if (p.trackId === null) {
    lastProblem = null
    return showToast({ icon: icon(d), text: `Nothing here is downloaded on ${nameOf(d)}`, detail: 'It’ll play when it’s back online.' })
  }
  // Several per-track problems in a row collapse into one.
  const now = Date.now()
  const again = lastProblem?.device === p.deviceId && now - lastProblem.at < 10_000
  lastProblem = { device: p.deviceId, at: now }
  // A single track's problem has no copy yet (asked Coral Web design); only the collapsed one shows.
  if (again) showToast({ icon: icon(d), text: `Some tracks couldn’t play on ${nameOf(d)}` })
}

/** The playing device went offline: stays until Play here or until anything plays. */
export function wentOfflineBanner(d: D, playHere: () => void) {
  showToast({ icon: icon(d), text: `${nameOf(d)} went offline`, detail: 'Pick up where it stopped.', sticky: true, tag: 'went-offline',
    action: { label: 'Play here', onClick: playHere } })
}

export const dismissWentOffline = () => dismissToast('went-offline')
