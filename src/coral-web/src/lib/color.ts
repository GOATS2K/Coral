/**
 * Cover colours, ported from the iOS app (Images.swift coverColors, Theme.swift CoverColors) so every client tints
 * the same way: a median cut of an 80×80 copy, scored by area^0.6 × (0.08 + chroma), ignoring near-black/white/grey.
 * With no colourful area the hue falls back to coral (5).
 */
export interface CoverColors {
  hue: number
  saturation: number
}

export const coral: CoverColors = { hue: 5, saturation: 1 }

type RGB = [number, number, number]

function pick(pixels: RGB[]): CoverColors {
  let boxes: RGB[][] = [pixels]
  while (boxes.length < 8) {
    boxes.sort((a, b) => b.length - a.length)
    let split: { i: number; ch: number } | null = null
    for (let i = 0; i < boxes.length; i++) {
      const lo: RGB = [1, 1, 1]
      const hi: RGB = [0, 0, 0]
      for (const p of boxes[i]) for (let c = 0; c < 3; c++) { lo[c] = Math.min(lo[c], p[c]); hi[c] = Math.max(hi[c], p[c]) }
      const r = [hi[0] - lo[0], hi[1] - lo[1], hi[2] - lo[2]]
      if (Math.max(...r) > 0) { split = { i, ch: r[0] >= r[1] && r[0] >= r[2] ? 0 : r[1] >= r[2] ? 1 : 2 }; break }
    }
    if (!split) break
    const { i, ch } = split
    const b = boxes.splice(i, 1)[0].sort((x, y) => x[ch] - y[ch])
    const half = Math.floor(b.length / 2)
    boxes = [...boxes, b.slice(0, half), b.slice(half)]
  }
  const total = pixels.length
  let best: { score: number; h: number; s: number } | null = null
  let biggest = { share: 0, h: 5, s: 1 }
  for (const b of boxes) {
    if (!b.length) continue
    const m = [0, 0, 0]
    for (const p of b) { m[0] += p[0]; m[1] += p[1]; m[2] += p[2] }
    m[0] /= b.length; m[1] /= b.length; m[2] /= b.length
    const mx = Math.max(...m), mn = Math.min(...m), d = mx - mn, l = (mx + mn) / 2
    const s = d === 0 ? 0 : d / (1 - Math.abs(2 * l - 1))
    let h = 0
    if (d > 0) {
      h = mx === m[0] ? ((m[1] - m[2]) / d) % 6 : mx === m[1] ? (m[2] - m[0]) / d + 2 : (m[0] - m[1]) / d + 4
      h = (h * 60 + 360) % 360
    }
    const share = b.length / total
    if (share > biggest.share) biggest = { share, h, s }
    if (!(d > 0.04 && l > 0.06 && l < 0.94)) continue
    const score = Math.pow(share, 0.6) * (0.08 + d)
    if (score > (best?.score ?? -1)) best = { score, h, s }
  }
  const p = best ?? biggest
  return { hue: Math.round(p.h), saturation: p.s }
}

const cache = new Map<string, Promise<CoverColors>>()

/** Reads a cover (same-origin, so the canvas isn't tainted) and picks its colours. */
export function coverColors(url: string | undefined): Promise<CoverColors> {
  if (!url) return Promise.resolve(coral)
  let p = cache.get(url)
  if (p === undefined) {
    p = new Promise<CoverColors>((resolve) => {
      const img = new Image()
      img.decoding = 'async'
      img.onload = () => {
        const n = 80
        const canvas = document.createElement('canvas')
        canvas.width = n
        canvas.height = n
        const ctx = canvas.getContext('2d', { willReadFrequently: true })
        if (!ctx) return resolve(coral)
        ctx.imageSmoothingQuality = 'high'
        ctx.drawImage(img, 0, 0, n, n)
        const data = ctx.getImageData(0, 0, n, n).data
        const px: RGB[] = []
        for (let i = 0; i < data.length; i += 4) px.push([data[i] / 255, data[i + 1] / 255, data[i + 2] / 255])
        resolve(pick(px))
      }
      img.onerror = () => resolve(coral)
      img.src = url
    })
    cache.set(url, p)
  }
  return p
}

// MARK: colour maths (CSS hsl, WCAG relative luminance)

function hslToRgb(h: number, s: number, l: number): RGB {
  const c = (1 - Math.abs(2 * l - 1)) * s
  const hp = (((h % 360) + 360) % 360) / 60
  const x = c * (1 - Math.abs((hp % 2) - 1))
  const [r, g, b] = hp < 1 ? [c, x, 0] : hp < 2 ? [x, c, 0] : hp < 3 ? [0, c, x] : hp < 4 ? [0, x, c] : hp < 5 ? [x, 0, c] : [c, 0, x]
  const m = l - c / 2
  return [r + m, g + m, b + m]
}

function luminance(h: number, s: number, l: number) {
  const f = (c: number) => (c <= 0.04045 ? c / 12.92 : Math.pow((c + 0.055) / 1.055, 2.4))
  const [r, g, b] = hslToRgb(h, s, l)
  return 0.2126 * f(r) + 0.7152 * f(g) + 0.0722 * f(b)
}

function lightnessAtMost(h: number, s: number, cap: number) {
  let lo = 0, hi = 0.6
  for (let i = 0; i < 30; i++) { const m = (lo + hi) / 2; if (luminance(h, s, m) <= cap) lo = m; else hi = m }
  return lo
}

function lightnessAtLeast(h: number, s: number, floor: number) {
  let lo = 0.5, hi = 1
  for (let i = 0; i < 30; i++) { const m = (lo + hi) / 2; if (luminance(h, s, m) >= floor) hi = m; else lo = m }
  return hi
}

const hsl = (h: number, s: number, l: number) => `hsl(${((h % 360) + 360) % 360} ${(s * 100).toFixed(1)}% ${(l * 100).toFixed(1)}%)`

/** The CSS variables a cover lights: accent fill and text, wash-tinted secondary, and the wash stops. */
export function coverVars(c: CoverColors, light: boolean): Record<string, string> {
  const h = c.hue
  if (light) {
    // README Tokens (54c646c): start at 36% and step down 0.5% until 4.5:1 on the wash top hsl(h 32% 84%).
    const top = luminance(h, 0.32, 0.84)
    let l = 0.36
    while (l > 0.1 && (top + 0.05) / (luminance(h, 0.35, l) + 0.05) < 4.5) l -= 0.005
    const accent = hsl(h, 0.35, l)
    // iOS R77: the playing row's title and bars start at 36% and drop 0.25% until luminance is at most 0.11.
    let p = 0.36
    while (p > 0.1 && luminance(h, 0.35, p) > 0.11) p -= 0.0025
    // Refactoring UI rules (aaed133): secondary text in the cover's hue, the lightest that keeps 4.6:1 on the wash top.
    const secondary = hsl(h, 0.25, lightnessAtMost(h, 0.25, (top + 0.05) / 4.6 - 0.05))
    return {
      '--playing': hsl(h, 0.35, p),
      '--accent': accent,
      '--accent-ink': '#FFFFFF',
      '--accent-text': accent,
      // On .82 glass over cover art: the dark scheme's accent text in both themes (README f6ca339).
      '--accent-text-art': hsl(h, 0.85, 0.85),
      '--accent-glow': `hsl(${h} 60% 50% / .18)`,
      '--wash-secondary': secondary,
      '--wash-0': hsl(h, 0.32, 0.84),
      '--wash-1': hsl(h, 0.22, 0.88),
      '--wash-2': hsl(h, 0.22, 0.88),
    }
  }
  const l = Math.max(0.66, lightnessAtLeast(h, 0.85, 0.21))
  const sats = [0.4, 0.36, 0.3]
  const hues = [h, h - 2, h - 6]
  const caps = [0.075, 0.055, 0.032]
  const ls = [0.35, 0.31, 0.23]
  const wash = hues.map((hh, i) => hsl(hh, sats[i], Math.min(ls[i], lightnessAtMost(hh, sats[i], caps[i]))))
  return {
    '--accent': hsl(h, 0.85, l),
    '--accent-ink': '#10141A',
    '--accent-text': hsl(h, 0.85, 0.85),
    '--accent-text-art': hsl(h, 0.85, 0.85),
    '--playing': hsl(h, 0.85, 0.85),
    '--accent-glow': `hsl(${h} 60% 50% / .3)`,
    // The darkest that keeps 4.6:1 on the wash's top band (luminance up to .075, its cap below): the header's details
    // sit there, and the spec's middle band (.055) measured 4.2:1 on the pixels.
    '--wash-secondary': hsl(h, 0.22, lightnessAtLeast(h, 0.22, 4.6 * 0.125 - 0.05)),
    '--wash-0': wash[0],
    '--wash-1': wash[1],
    '--wash-2': wash[2],
  }
}

// MARK: dominant colour (Round W15, the album card's play circle; README dom.py)

export interface Dominant {
  /** The circle's fill. */
  fill: string
  /** #10141A or white, whichever has more contrast on the fill. */
  ink: string
}

const grey: Dominant = { fill: 'hsl(0 0% 50%)', ink: '#10141A' }
const domCache = new Map<string, Promise<Dominant>>()

/**
 * A 48×48 copy binned by HLS hue into 18 bins plus grey (chroma < .08), skipping L < 8% and > 95%. The bin with the
 * most area, counting half of each neighbour, wins; grey only when coloured pixels are under 12%. Its circular mean
 * hue, saturation capped at 40%, lightness clamped to 32–72%.
 */
function dominant(data: Uint8ClampedArray): Dominant {
  const n = new Array<number>(18).fill(0), cos = [...n], sin = [...n], sat = [...n], lig = [...n]
  let greyN = 0, greyL = 0, counted = 0
  for (let i = 0; i < data.length; i += 4) {
    const r = data[i] / 255, g = data[i + 1] / 255, b = data[i + 2] / 255
    const mx = Math.max(r, g, b), mn = Math.min(r, g, b), l = (mx + mn) / 2
    if (l < 0.08 || l > 0.95) continue
    counted++
    const d = mx - mn
    if (d < 0.08) { greyN++; greyL += l; continue }
    const s = d / (1 - Math.abs(2 * l - 1))
    let h = mx === r ? ((g - b) / d) % 6 : mx === g ? (b - r) / d + 2 : (r - g) / d + 4
    h = ((h / 6) % 1 + 1) % 1
    const k = Math.floor(h * 18) % 18
    n[k]++; cos[k] += Math.cos(h * 2 * Math.PI); sin[k] += Math.sin(h * 2 * Math.PI); sat[k] += s; lig[k] += l
  }
  const coloured = counted - greyN
  const clampL = (l: number) => Math.min(0.72, Math.max(0.32, l))
  let h = 0, s = 0, l: number
  if (!counted) return grey
  if (coloured < 0.12 * counted) {
    l = clampL(greyL / greyN)
  } else {
    let k = 0, best = -1
    for (let i = 0; i < 18; i++) {
      const score = n[i] + 0.5 * (n[(i + 17) % 18] + n[(i + 1) % 18])
      if (score > best) { best = score; k = i }
    }
    h = ((Math.atan2(sin[k], cos[k]) / (2 * Math.PI)) % 1 + 1) % 1 * 360
    s = Math.min(sat[k] / n[k], 0.4)
    l = clampL(lig[k] / n[k])
  }
  const fill = luminance(h, s, l)
  const dark = 0.00685 // #10141A
  const ink = (fill + 0.05) / (dark + 0.05) >= 1.05 / (fill + 0.05) ? '#10141A' : '#FFFFFF'
  return { fill: hsl(h, s, l), ink }
}

/** The dominant colour of a cover, or of a playlist's mosaic (up to four covers drawn as its 2×2). */
export function dominantColor(urls: string[]): Promise<Dominant> {
  const list = urls.length < 4 ? urls.slice(0, 1) : urls.slice(0, 4)
  if (!list.length) return Promise.resolve(grey)
  const key = list.join('|')
  let p = domCache.get(key)
  if (p === undefined) {
    p = Promise.all(list.map((u) => new Promise<HTMLImageElement | null>((resolve) => {
      const img = new Image()
      img.onload = () => resolve(img)
      img.onerror = () => resolve(null)
      img.src = u
    }))).then((imgs) => {
      const size = 48
      const canvas = document.createElement('canvas')
      canvas.width = size
      canvas.height = size
      const ctx = canvas.getContext('2d', { willReadFrequently: true })
      if (!ctx || imgs.every((i) => !i)) return grey
      const q = imgs.length === 1 ? size : size / 2
      imgs.forEach((img, i) => { if (img) ctx.drawImage(img, (i % 2) * q, Math.floor(i / 2) * q, q, q) })
      return dominant(ctx.getImageData(0, 0, size, size).data)
    })
    domCache.set(key, p)
  }
  return p
}
