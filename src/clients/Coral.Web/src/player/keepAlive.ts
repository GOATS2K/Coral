/**
 * An inaudible clip for a tab that controls another device: browsers show a media session only for a page that plays
 * audio (Chromium: MediaSessionController::IsMediaSessionNeeded, unmuted audio with volume > 0; Firefox: the element
 * must be audible, its AudibilityMonitor reads the samples against -72 dBFS, so digital silence shows nothing).
 *
 * A 10 Hz sine (below hearing) at about -66 dBFS, 16-bit mono 8 kHz, 10 s (Chromium treats under 5 s as transient,
 * Firefox wants 3 s), looped, built here as a WAV Blob: nothing is fetched from the server. Its own element, never the
 * engine's.
 */

const rate = 8000
const seconds = 10

function wav() {
  const samples = rate * seconds
  const buf = new ArrayBuffer(44 + samples * 2)
  const v = new DataView(buf)
  const text = (at: number, s: string) => { for (let i = 0; i < s.length; i++) v.setUint8(at + i, s.charCodeAt(i)) }
  text(0, 'RIFF'); v.setUint32(4, 36 + samples * 2, true); text(8, 'WAVE')
  text(12, 'fmt '); v.setUint32(16, 16, true); v.setUint16(20, 1, true); v.setUint16(22, 1, true)
  v.setUint32(24, rate, true); v.setUint32(28, rate * 2, true); v.setUint16(32, 2, true); v.setUint16(34, 16, true)
  text(36, 'data'); v.setUint32(40, samples * 2, true)
  // 10 Hz fits a whole number of periods into 10 s, so the loop has no click.
  for (let i = 0; i < samples; i++) v.setInt16(44 + i * 2, Math.round(16 * Math.sin(2 * Math.PI * 10 * i / rate)), true)
  return new Blob([buf], { type: 'audio/wav' })
}

let audio: HTMLAudioElement | null = null
let url: string | null = null
let wanted = false

/** Plays (or resumes) the clip. Refused without a click on the page yet: logged, the next state change tries again. */
export function start() {
  wanted = true
  if (!audio) {
    audio = new Audio()
    audio.loop = true
    audio.volume = 0.05
  }
  if (!url) {
    url = URL.createObjectURL(wav())
    audio.src = url
  }
  if (!audio.paused) return
  const a = audio
  a.play().catch((e: unknown) => {
    if (audio === a && wanted) console.info('[mediaSession] keep-alive refused (no click on this page yet?)', e)
  })
}

/** Paused with the remote, so the OS shows paused. */
export function pause() {
  wanted = false
  audio?.pause()
}

/** Control ended: unloads the clip. */
export function stop() {
  wanted = false
  if (!audio) return
  audio.pause()
  if (url) {
    audio.removeAttribute('src')
    audio.load()
    URL.revokeObjectURL(url)
    url = null
  }
}

export const playing = () => !!audio && !audio.paused
