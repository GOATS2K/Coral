/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { expect } from './mock-api.ts'

/**
 * Records what the player's audio element plays, sample by sample: the element goes through
 * createMediaElementSource into an AudioWorklet on an AudioContext at 44.1 kHz (the fixtures' rate, so nothing is
 * resampled). Then compares it with the tracks it should be, joined, and reports each join.
 */

const worklet = `
class Capture extends AudioWorkletProcessor {
  process(inputs) {
    // With nothing playing, Chromium gives silence and Firefox gives no channel. Record both as silence.
    const ch = inputs[0] && inputs[0][0]
    this.port.postMessage(ch && ch.length ? ch.slice() : new Float32Array(128))
    return true
  }
}
registerProcessor('capture', Capture)
`

/** Starts recording the engine's audio element (call before playback starts). */
export async function startCapture(page: Page) {
  await page.waitForFunction(() => 'audio' in ((window as unknown as { __coral?: object }).__coral ?? {}))
  await page.evaluate(async (code) => {
    const w = window as unknown as { __coral: { audio: HTMLAudioElement }; __cap: unknown }
    const ctx = new AudioContext({ sampleRate: 44100 })
    await ctx.audioWorklet.addModule(URL.createObjectURL(new Blob([code], { type: 'text/javascript' })))
    const node = new AudioWorkletNode(ctx, 'capture')
    const cap = { chunks: [] as Float32Array[], ended: false, done: false, quiet: 0 }
    w.__cap = cap
    node.port.onmessage = (e: MessageEvent<Float32Array>) => {
      if (cap.done) return
      cap.chunks.push(e.data)
      // After `ended`, 4096 silent samples in a row: everything the element played has come through.
      if (cap.ended) {
        cap.quiet = e.data.every((v) => v === 0) ? cap.quiet + e.data.length : 0
        if (cap.quiet >= 4096) cap.done = true
      }
    }
    w.__coral.audio.addEventListener('ended', () => { cap.ended = true })
    ctx.createMediaElementSource(w.__coral.audio).connect(node)
    node.connect(ctx.destination)
    await ctx.resume()
  }, worklet)
}

const toInt16 = (b64: string) => {
  const buf = Buffer.from(b64, 'base64')
  return new Int16Array(buf.buffer, buf.byteOffset, buf.byteLength / 2)
}

/** Waits for the element's `ended` and the silence after it; returns the recording as 16-bit samples. */
export async function finishCapture(page: Page, timeout = 30_000): Promise<Int16Array> {
  await expect.poll(() => page.evaluate(() => (window as unknown as { __cap: { done: boolean } }).__cap.done), { timeout }).toBe(true)
  return toInt16(await page.evaluate(() => {
    const cap = (window as unknown as { __cap: { chunks: Float32Array[] } }).__cap
    const n = cap.chunks.reduce((a, c) => a + c.length, 0)
    const out = new Int16Array(n)
    let i = 0
    for (const c of cap.chunks) for (const v of c) out[i++] = Math.max(-32768, Math.min(32767, Math.round(v * 32768)))
    let s = ''
    const bytes = new Uint8Array(out.buffer)
    for (let k = 0; k < bytes.length; k += 0x8000) s += String.fromCharCode(...bytes.subarray(k, k + 0x8000))
    return btoa(s)
  }))
}

/** A fixture track's own samples (its .flac decoded at its rate), as 16-bit. */
export async function reference(page: Page, name: string): Promise<Int16Array> {
  return toInt16(await page.evaluate(async (n) => {
    const data = await (await fetch(`/e2e-gapless/${n}.flac`)).arrayBuffer()
    const buf = await new OfflineAudioContext(1, 1, 44100).decodeAudioData(data)
    const ch = buf.getChannelData(0)
    const out = new Int16Array(ch.length)
    for (let i = 0; i < ch.length; i++) out[i] = Math.max(-32768, Math.min(32767, Math.round(ch[i] * 32768)))
    let s = ''
    const bytes = new Uint8Array(out.buffer)
    for (let k = 0; k < bytes.length; k += 0x8000) s += String.fromCharCode(...bytes.subarray(k, k + 0x8000))
    return btoa(s)
  }, name))
}

export interface Join {
  /** The join's place in the expected audio (samples). */
  at: number
  /** Samples missing (negative) or extra (positive) at the join; 0 is exact. */
  shift: number
  /** The longest run of silence within 2000 samples of the join. */
  silence: number
  /** The largest difference in the 512 samples after the join, in 16-bit steps. */
  maxDiff: number
}

export interface Comparison {
  /** Where the recording starts in the expected audio (0 unless playback started part-way). */
  from: number
  /** Samples compared, and the expected length from `from`. */
  compared: number
  expected: number
  /** The largest difference over everything compared, in 16-bit steps. */
  maxDiff: number
  /** The first compared sample off by more than the tolerance (expected index), or -1. */
  firstBad: number
  joins: Join[]
}

const match = (a: Int16Array, ai: number, b: Int16Array, bi: number, n: number, tol: number) => {
  for (let k = 0; k < n; k++) if (Math.abs(a[ai + k] - b[bi + k]) > tol) return false
  return true
}

/** Compares the recording with `parts` joined; tolerance in 16-bit steps (rounding). */
export function compare(cap: Int16Array, parts: Int16Array[], tol = 1): Comparison {
  const total = parts.reduce((a, p) => a + p.length, 0)
  const exp = new Int16Array(total)
  const joinsAt: number[] = []
  let o = 0
  for (const p of parts) {
    if (o) joinsAt.push(o)
    exp.set(p, o)
    o += p.length
  }
  const c0 = cap.findIndex((v) => Math.abs(v) >= 16)
  if (c0 < 0) throw new Error('the recording is silent')
  let e0 = -1
  for (let e = 0; e + 512 <= exp.length; e++) if (match(cap, c0, exp, e, 512, tol)) { e0 = e; break }
  if (e0 < 0) throw new Error('the recording does not start like the expected audio')
  let maxDiff = 0
  let firstBad = -1
  let k = 0
  for (; c0 + k < cap.length && e0 + k < exp.length; k++) {
    const d = Math.abs(cap[c0 + k] - exp[e0 + k])
    if (d > maxDiff) maxDiff = d
    if (d > tol && firstBad < 0) firstBad = e0 + k
  }
  const joins = joinsAt.filter((j) => j > e0).map((at): Join => {
    const c = c0 + (at - e0)
    let shift = 0
    let best = Infinity
    for (let d = -2000; d <= 2000; d++) {
      if (c + d < 0 || c + d + 512 > cap.length) continue
      let sum = 0
      for (let i = 0; i < 512 && sum < best; i++) sum += Math.abs(cap[c + d + i] - exp[at + i])
      if (sum < best || (sum === best && Math.abs(d) < Math.abs(shift))) { best = sum; shift = d }
    }
    let silence = 0
    let run = 0
    for (let i = Math.max(0, c - 2000); i < Math.min(cap.length, c + 2000); i++) {
      run = cap[i] === 0 ? run + 1 : 0
      if (run > silence) silence = run
    }
    let jd = 0
    for (let i = 0; i < 512 && c + i < cap.length; i++) jd = Math.max(jd, Math.abs(cap[c + i] - exp[at + i]))
    return { at, shift, silence, maxDiff: jd }
  })
  return { from: e0, compared: k, expected: exp.length - e0, maxDiff, firstBad, joins }
}

/** Where `part` starts in the recording (exact match of its first 512 samples), searching from `from`; -1 if nowhere. */
export function find(cap: Int16Array, part: Int16Array, from = 0, tol = 1) {
  for (let c = from; c + 512 <= cap.length; c++) if (match(cap, c, part, 0, 512, tol)) return c
  return -1
}

export interface AroundJoin {
  /** Matching samples before and after the join (the recording is aligned on the join). */
  before: number
  after: number
  /** Expected samples after the join. */
  expectedAfter: number
  maxDiff: number
}

/**
 * Compares around one join: aligns the recording on where `parts[index]` starts, then counts matching samples
 * backwards (into the part before, e.g. back to a seek point) and forwards to the end. Exact joins match on both sides.
 */
export function compareAround(cap: Int16Array, parts: Int16Array[], index: number, tol = 1): AroundJoin {
  const total = parts.reduce((a, p) => a + p.length, 0)
  const exp = new Int16Array(total)
  let o = 0
  let at = 0
  parts.forEach((p, i) => { if (i === index) at = o; exp.set(p, o); o += p.length })
  const c = find(cap, parts[index], 0, tol)
  if (c < 0) throw new Error(`part ${index} is not in the recording`)
  let before = 0
  while (c - before - 1 >= 0 && at - before - 1 >= 0 && Math.abs(cap[c - before - 1] - exp[at - before - 1]) <= tol) before++
  let after = 0
  let maxDiff = 0
  while (c + after < cap.length && at + after < exp.length) {
    const d = Math.abs(cap[c + after] - exp[at + after])
    if (d > tol) break
    maxDiff = Math.max(maxDiff, d)
    after++
  }
  return { before, after, expectedAfter: exp.length - at, maxDiff }
}
