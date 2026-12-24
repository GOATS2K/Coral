import type { Artist, SimpleAlbum } from '../api/client'
import { byRelease } from './releaseOrder'

export type ReleaseKind = 'albums' | 'eps' | 'singles' | 'featured' | 'remixer' | 'appears'
export type ReleaseGroup = { id: ReleaseKind; title: string; list: SimpleAlbum[]; sub: 'type' | 'artist' | 'compilation' }

const eps = ['EP', 'MiniAlbum']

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

/** Newest, Oldest or Title. Newest and Oldest go by the full date within a year. */
export function orderReleases(list: SimpleAlbum[], sort: string) {
  if (sort === 'title') return [...list].sort((x, y) => x.name.localeCompare(y.name, undefined, { sensitivity: 'base' }))
  return [...list].sort(byRelease(sort !== 'oldest'))
}

/** Releases per request of GET /api/artists/{id}/discography. */
export const discographyPageSize = 20

/**
 * The page of the discography request each release is on. The server lists the releases as the page's types do, each
 * type newest first, whatever the sort on screen.
 */
export function discographyPages(groups: ReleaseGroup[]) {
  const pages = new Map<string, number>()
  groups.flatMap((g) => orderReleases(g.list, 'newest')).forEach((r, i) => pages.set(r.id, Math.floor(i / discographyPageSize)))
  return pages
}
