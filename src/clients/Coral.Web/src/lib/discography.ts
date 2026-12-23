import type { Artist, SimpleAlbum } from '../api/client'

export type ReleaseKind = 'albums' | 'eps' | 'singles' | 'featured' | 'remixer' | 'appears'
export type ReleaseGroup = { id: ReleaseKind; title: string; list: SimpleAlbum[]; sub: 'type' | 'artist' | 'compilation' }

const eps = ['EP', 'MiniAlbum']

/** Newest year first, then the newest added. */
export const newest = (x: SimpleAlbum, y: SimpleAlbum) => (y.releaseYear || 0) - (x.releaseYear || 0) || y.createdAt.localeCompare(x.createdAt)

/**
 * The artist's releases by type, in the type order: own Albums, EPs and Singles, then Featured in, Remixer in and
 * Appears in. Each release is listed once. A type with no releases is left out.
 */
export function releaseGroups(a: Artist): ReleaseGroup[] {
  const releases = a.releases
  const seen = new Set(releases.map((r) => r.id))
  const fresh = (list: SimpleAlbum[]) => list.filter((r) => !seen.has(r.id) && seen.add(r.id))
  const groups: ReleaseGroup[] = [
    { id: 'albums', title: 'Albums', list: releases.filter((r) => !eps.includes(r.type ?? '') && r.type !== 'Single'), sub: 'type' },
    { id: 'eps', title: 'EPs', list: releases.filter((r) => eps.includes(r.type ?? '')), sub: 'type' },
    { id: 'singles', title: 'Singles', list: releases.filter((r) => r.type === 'Single'), sub: 'type' },
    { id: 'featured', title: 'Featured in', list: fresh(a.featuredIn), sub: 'artist' },
    { id: 'remixer', title: 'Remixer in', list: fresh(a.remixerIn), sub: 'artist' },
    { id: 'appears', title: 'Appears in', list: fresh(a.inCompilation), sub: 'compilation' },
  ]
  return groups.filter((g) => g.list.length)
}

/** Newest, Oldest or Title, as on the old Discography page. */
export function orderReleases(list: SimpleAlbum[], sort: string) {
  if (sort === 'title') return [...list].sort((x, y) => x.name.localeCompare(y.name, undefined, { sensitivity: 'base' }))
  const sorted = [...list].sort(newest)
  return sort === 'oldest' ? sorted.reverse() : sorted
}
