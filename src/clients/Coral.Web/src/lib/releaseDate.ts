import type { SimpleAlbum } from '../api/client'

/** An album's release date to show, and the same with the month's full name for screen readers. */
export type ReleaseDateText = { short: string; full: string }

/**
 * When an album came out, with only the parts its files have: "14 May 2021", "May 2021" or "2021", in the browser's
 * language and order. A date that can't be read gives the year alone; null without a year.
 */
export function releaseDate(a: Pick<SimpleAlbum, 'releaseYear' | 'releaseDate'>, locale?: string): ReleaseDateText | null {
  const parts = /^(\d{4})(?:-(\d{2})(?:-(\d{2}))?)?$/.exec(a.releaseDate ?? '')
  const [year, month, day] = parts ? parts.slice(1).map((p) => p && Number(p)) as [number, number?, number?] : [0]
  // Made and written in UTC, so no time zone moves it. setUTCFullYear, because Date.UTC reads year 21 as 1921.
  const date = new Date(0)
  date.setUTCFullYear(year, (month ?? 1) - 1, day ?? 1)
  // An impossible date rolls over ("2021-02-30" is 2 March), so its month or day differs.
  const real = year > 0 && date.getUTCMonth() + 1 === (month ?? 1) && date.getUTCDate() === (day ?? 1)

  if (!real || !month) {
    const known = real ? year : a.releaseYear
    return known > 0 ? { short: String(known), full: String(known) } : null
  }
  const write = (name: 'short' | 'long') => new Intl.DateTimeFormat(locale, {
    calendar: 'gregory', timeZone: 'UTC', year: 'numeric', month: name, day: day ? 'numeric' : undefined,
  }).format(date)
  return { short: write('short'), full: write('long') }
}
