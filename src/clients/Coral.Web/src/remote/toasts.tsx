import { DeviceGlyph } from '../ui/icons'
import { device as thisBrowser } from '../lib/device'
import { dismissToast, showToast } from '../state/toast'
import type { PlaybackDevice, PlaybackProblem, TransferFailure } from './types'

/** Play on banners: the toast as two lines with the device's kind glyph. */

type D = Pick<PlaybackDevice, 'name' | 'kind'> | undefined
const icon = (d: D) => <DeviceGlyph kind={d?.kind ?? 'Desktop'} size={20} />
const nameOf = (d: D) => d?.name ?? 'the other device'

/**
 * A failed transfer. stayedOn: the third device the music stayed on, null for this browser,
 * or 'nothing' when nothing is loaded anywhere: then the title only.
 */
export function failureToast(d: D, reason: TransferFailure, stayedOn?: D | null | 'nothing') {
  // Click-in-the-tab is for browser targets only; the browser that refused names itself.
  if (reason === 'NeedsUserGesture' && (!d || d.kind === 'Web')) {
    return showToast({ icon: icon(d), text: `Couldn’t play on ${d?.name ?? thisBrowser.name}`, detail: 'Click in the Coral tab there, then try again.' })
  }
  if (reason === 'Timeout') return showToast({ icon: icon(d), text: `Couldn’t play on ${nameOf(d)}`, detail: 'It didn’t respond. Check that Coral is open there.' })
  if (stayedOn === 'nothing') return showToast({ icon: icon(d), text: `Couldn’t play on ${nameOf(d)}` })
  showToast({ icon: icon(d), text: `Couldn’t play on ${nameOf(d)}`, detail: `The music stayed on ${stayedOn ? stayedOn.name : 'this browser'}.` })
}

let lastProblem: { device: string; at: number } | null = null
export function problemToast(d: D & { id?: string }, p: PlaybackProblem, title?: string) {
  // A Play sent to a browser tab nobody has clicked: the NeedsUserGesture copy, as for a transfer.
  if (p.reason === 'NeedsUserGesture' && (!d || d.kind === 'Web')) { lastProblem = null; return failureToast(d, 'NeedsUserGesture') }
  // Nothing in the request could play; a non-browser's NeedsUserGesture lands here too.
  if (p.trackId === null) {
    lastProblem = null
    if (p.reason === 'NotDownloaded') return showToast({ icon: icon(d), text: `Nothing here is downloaded on ${nameOf(d)}`, detail: 'Download it there, then try again.' })
    return showToast({ icon: icon(d), text: `Couldn’t play this on ${nameOf(d)}` })
  }
  // Several per-track problems in a row collapse into one.
  const now = Date.now()
  const again = lastProblem?.device === p.deviceId && now - lastProblem.at < 10_000
  lastProblem = { device: p.deviceId, at: now }
  if (again) return showToast({ icon: icon(d), text: `Some tracks couldn’t play on ${nameOf(d)}` })
  // One track: the same copy for every reason.
  const rest = `couldn’t play on ${nameOf(d).replace(/ /g, '\u00a0')}`
  // Without a title (the track isn't in our queue): no quotes.
  showToast({ icon: icon(d), ...(title ? { title, text: rest } : { text: `A track ${rest}` }), detail: 'Skipped to the next track.' })
}

/** The playing device went offline: stays until Play here, anything plays, the device is back, or Esc. */
export function wentOfflineBanner(d: D, playHere: () => void) {
  showToast({ icon: icon(d), text: `${nameOf(d)} went offline`, detail: 'Continue here from where it stopped.', sticky: true, tag: 'went-offline',
    action: { label: 'Play here', onClick: playHere } })
}

export const dismissWentOffline = () => dismissToast('went-offline')
