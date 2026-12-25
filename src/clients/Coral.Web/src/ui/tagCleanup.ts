/** Cleaning up file names before a template reads them: find and replace, then the casing of the tags. */
export type Case = 'keep' | 'title' | 'sentence' | 'lower' | 'upper'
export interface Swap { find: string; replace: string }
export interface Cleanup { swaps: Swap[]; case: Case }
export const noCleanup: Cleanup = { swaps: [{ find: '', replace: '' }], case: 'keep' }

/** Replaces plain text, not a pattern, in any casing. Spaces left double or at the ends go. */
export function swapText(text: string, swaps: Swap[]) {
  const used = swaps.filter((s) => s.find)
  if (!used.length) return text
  return used.reduce((t, s) => t.replace(new RegExp(s.find.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'), 'gi'), () => s.replace), text).replace(/ {2,}/g, ' ').trim()
}

const alwaysUpper = /^(vip|dj|mc|ep|lp|uk|usa|ii|iii|iv)$/i
const alwaysLower = /^(x|feat|ft|vs|v\d+)$/i
/** Capitals inside a word are on purpose: VIP, McCartney, dBridge. */
const deliberate = /\p{L}\p{Lu}/u

const word = (w: string, capital: boolean) => {
  if (alwaysUpper.test(w)) return w.toUpperCase()
  if (alwaysLower.test(w)) return w.toLowerCase()
  if (deliberate.test(w)) return w
  return capital ? w[0].toUpperCase() + w.slice(1).toLowerCase() : w.toLowerCase()
}

export function applyCase(text: string, to: Case) {
  if (to === 'keep') return text
  if (to === 'lower') return text.toLowerCase()
  if (to === 'upper') return text.toUpperCase()
  // All in capitals: they say nothing about single words.
  const shouting = /\p{Lu}.*\s.*\p{Lu}/u.test(text) && !/\p{Ll}/u.test(text)
  let first = true
  return (shouting ? text.toLowerCase() : text).replace(/[\p{L}\p{N}][\p{L}\p{N}'’]*/gu, (w) => {
    const capital = to === 'title' || first
    first = false
    return word(w, capital)
  })
}

/** Codes keep their casing. */
export const hasCase = (key: string) => !['catalognumber', 'isrc', 'upc', 'initialkey'].includes(key)
