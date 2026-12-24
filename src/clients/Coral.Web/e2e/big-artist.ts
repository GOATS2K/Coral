import type { Page } from '@playwright/test'
import { albums } from './mock-api.ts'

const [low] = albums
const artistId = low.artists[0].id

/**
 * 300 releases (100 albums, 100 EPs, 100 singles) of 10 tracks each, every 7th on two discs, answered as the server
 * pages them. `failing` makes the discography and album requests fail with a 500 while it is true.
 */
export async function bigArtist(page: Page) {
  const types = ['Album', 'EP', 'Single'] as const
  const big = Array.from({ length: 300 }, (_, i) => {
    const id = `00000000-0000-4000-8000-${String(900000000000 + i)}`
    const name = `${types[Math.floor(i / 100)]} ${i % 100 + 1}`
    const discs = i % 7 === 3 ? 2 : 1
    const tracks = Array.from({ length: 10 }, (_, t) => ({
      ...low.tracks[0], id: `00000000-0000-4000-8001-${String(i * 100 + t).padStart(12, '0')}`, title: `${name} track ${t + 1}`,
      trackNumber: t + 1, discNumber: discs === 2 && t >= 5 ? 2 : 1, sortIndex: t + 1, album: { id, name },
    }))
    return { ...low, id, name, type: types[Math.floor(i / 100)], releaseYear: 2020 - (i % 100), trackCount: 10, discCount: discs, tracks }
  })
  const state = { asked: [] as number[], albums: 0, failing: false }
  await page.route(`**/api/artists/${artistId}`, (route) => route.fulfill({
    json: { ...low.artists[0], favorited: false, releases: big.map((a) => ({ ...a, tracks: undefined, genres: undefined })), featuredIn: [], remixerIn: [], inCompilation: [] },
  }))
  await page.route(`**/api/artists/${artistId}/discography*`, (route) => {
    const url = new URL(route.request().url())
    const offset = Number(url.searchParams.get('offset'))
    state.asked.push(offset)
    if (state.failing) return route.fulfill({ status: 500, json: { error: 'Something went wrong.' } })
    const data = big.slice(offset, offset + Number(url.searchParams.get('limit')))
    return route.fulfill({ json: { data, totalRecords: big.length, resultCount: data.length, availableRecords: big.length - offset - data.length } })
  })
  await page.route('**/api/albums/00000000-0000-4000-8000-9*', (route) => {
    state.albums++
    if (state.failing) return route.fulfill({ status: 500, json: { error: 'Something went wrong.' } })
    const a = big.find((x) => route.request().url().endsWith(x.id))
    return a ? route.fulfill({ json: a }) : route.fulfill({ status: 404, json: { error: 'Not found' } })
  })
  return { big, asked: state.asked, state }
}
