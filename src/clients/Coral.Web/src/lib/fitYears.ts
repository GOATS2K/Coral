/**
 * "Artist · Year" subtitles: when the artist truncates, the year follows the ellipsis directly ("Long Arti… · 1993")
 * instead of after a gap. The text stays whole in the DOM, so screen readers read it all; the
 * artist span gets the width of the longest prefix + "…" that fits, and CSS draws that same ellipsis.
 * One ResizeObserver entry per grid, not per card; subtitles that don't overflow are left alone.
 */
const grids = new Set<Element>()
const pending = new Set<Element>()
let frame = 0
let ctx: CanvasRenderingContext2D | null = null

const observer = typeof ResizeObserver === 'undefined' ? null : new ResizeObserver((entries) => {
  // A panel is being dragged: measuring all texts for each movement is slow. fitYearsAgain() follows at its end.
  if (document.body.classList.contains('resizing')) return
  for (const e of entries) schedule(e.target)
})

export const fitYearsAgain = () => grids.forEach(schedule)

function schedule(grid: Element) {
  pending.add(grid)
  if (!frame) frame = requestAnimationFrame(run)
}

/** Called by each subtitle when it mounts or its text changes: watches its grid (or the subtitle alone outside one). */
export function fitYear(el: HTMLElement | null) {
  const grid = el?.closest('.cards, .album-rows') ?? el?.parentElement
  if (!grid || !observer) return
  if (!grids.has(grid)) {
    grids.add(grid)
    observer.observe(grid) // fires once now, then on every resize
  } else schedule(grid)
}

// Widths change when a web font arrives, which can be after fonts.ready first resolved.
if (typeof document !== 'undefined' && document.fonts) {
  void document.fonts.ready.then(() => grids.forEach(schedule))
  document.fonts.addEventListener('loadingdone', () => grids.forEach(schedule))
}

function run() {
  frame = 0
  const rows: { ell: HTMLElement; yr: HTMLElement; box: HTMLElement }[] = []
  for (const grid of pending) {
    if (!grid.isConnected) { observer?.unobserve(grid); grids.delete(grid); continue }
    grid.querySelectorAll<HTMLElement>('i.split').forEach((box) => {
      const ell = box.querySelector<HTMLElement>('.ell')
      const yr = box.querySelector<HTMLElement>('.yr')
      if (ell && yr) rows.push({ ell, yr, box })
    })
  }
  pending.clear()
  // Writes, then reads, then writes: one layout for the whole pass.
  for (const r of rows) r.ell.style.width = ''
  const measured = rows.map((r) => ({ ...r, avail: r.box.clientWidth - r.yr.offsetWidth, full: r.ell.scrollWidth }))
  for (const { ell, avail, full } of measured) {
    if (full <= avail || avail <= 0) continue
    ell.style.width = `${trimmedWidth(ell, avail).toFixed(2)}px`
  }
}

/**
 * The width of the longest prefix + "…" that fits in avail, trailing spaces and separators dropped ("Neptune…", not
 * "Neptune,…"). Prefixes are measured on the
 * rendered text with a Range, the "…" with canvas, plus .5px so CSS keeps the same prefix (the next
 * character is always wider than that). Fractional widths: rounding up shows as a gap.
 */
function trimmedWidth(el: HTMLElement, avail: number) {
  const node = el.firstChild
  ctx ??= document.createElement('canvas').getContext('2d')
  if (!node || node.nodeType !== Node.TEXT_NODE || !ctx) return avail
  const style = getComputedStyle(el)
  ctx.font = style.font
  const dots = ctx.measureText('…').width
  const text = node.textContent ?? ''
  const range = document.createRange()
  const width = (n: number) => {
    range.setStart(node, 0)
    range.setEnd(node, text.slice(0, n).replace(/[\s,;:·/&.\-–—]+$/u, '').length)
    return range.getBoundingClientRect().width + dots
  }
  let lo = 0
  let hi = text.length
  while (lo < hi) {
    const mid = (lo + hi + 1) >> 1
    if (width(mid) + 0.5 <= avail) lo = mid
    else hi = mid - 1
  }
  return Math.min(avail, width(lo) + 0.5)
}
