import type { SimpleAlbum } from '../api/client'

type Release = Pick<SimpleAlbum, 'name' | 'releaseYear' | 'releaseDate'>

/** The year a release sorts by: a date that can't exist leaves releaseYear empty, and releaseDate still has it. */
const yearOf = (a: Release) => a.releaseYear || Number(a.releaseDate?.slice(0, 4)) || 0
/**
 * Releases by year, newest or oldest first. In a year the full dates come first ("2021-05-14", then "2021-05", then
 * "2021"), by date in the same direction, then by name.
 */
export const byRelease = (newest = true) => (x: Release, y: Release) => {
  const direction = newest ? -1 : 1
  return direction * (yearOf(x) - yearOf(y))
    || (y.releaseDate?.length ?? 0) - (x.releaseDate?.length ?? 0)
    || direction * (x.releaseDate ?? '').localeCompare(y.releaseDate ?? '')
    || x.name.localeCompare(y.name, undefined, { sensitivity: 'base', numeric: true })
}
