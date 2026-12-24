import { albums, expect, real, test } from './mock-api.ts'
import type { Page } from '@playwright/test'

// The artist page: one line per release with its tracks (list), or covers (grid). Tidal Lines has the fake library's
// three albums (mock-api.ts).
test.skip(real, 'uses the fake library')

const artistId = albums[0].artists[0].id
const [low, salt, harbour] = albums

async function open(page: Page, view: 'list' | 'grid' = 'list') {
  await page.addInitScript((v) => localStorage.setItem('coral.artist.view', JSON.stringify(v)), view)
  await page.goto(`/artists/${artistId}`)
  await expect(page.getByRole('heading', { level: 1, name: 'Tidal Lines' })).toBeVisible()
}

const release = (page: Page, name: string) => page.getByRole('region', { name, exact: true })
/** Scrolls a release into view. A release out of reach is one box, and its drawn block takes the box's place. */
async function see(page: Page, name: string) {
  await expect(async () => {
    await release(page, name).scrollIntoViewIfNeeded({ timeout: 1000 })
    await expect(release(page, name).locator('.rb-line')).toBeVisible({ timeout: 1000 })
  }).toPass()
}
// The fake albums have no covers, so a card's name is "No cover Salt Marsh 2022".
const cover = (page: Page, a: typeof low) => page.getByRole('link', { name: new RegExp(`${a.name} ${a.releaseYear}$`) })

test('the list shows every release with its tracks, newest first', async ({ page, isMobile }) => {
  await open(page)
  await expect(page.getByText('3 albums', { exact: true })).toBeVisible()
  // Phones leave out the Discography heading: the bar with the sort and the view comes first.
  await expect(page.getByRole('heading', { level: 2, name: 'Discography' })).toHaveCount(isMobile ? 0 : 1)
  const titles = page.locator('.release-block h3')
  await expect(titles).toHaveText([harbour.name, salt.name, low.name])
  for (const a of [harbour, low]) {
    const r = release(page, a.name)
    await see(page, a.name)
    await expect(r.getByText(`${a.releaseYear} · 3 tracks`)).toBeVisible()
    await expect(r.getByRole('listitem')).toHaveCount(3)
  }
})

test('a click on a track plays it, and the title opens the album', async ({ page }) => {
  await open(page)
  const r = release(page, salt.name)
  await see(page, salt.name)
  const row = r.locator('.tr', { hasText: `${salt.name} 2` })
  await row.click()
  await expect(row).toHaveClass(/playing/)
  await r.getByRole('heading', { name: salt.name }).getByRole('link').click()
  await expect(page).toHaveURL(new RegExp(`/albums/${salt.id}$`))
})

test('wide: the icons sit beside the title; phones: a Play circle at the right', async ({ page, isMobile }) => {
  await open(page)
  const r = release(page, harbour.name)
  const icons = [`Play ${harbour.name}`, `Shuffle ${harbour.name}`, 'Add to favourites', `More options for ${harbour.name}`]
  for (const name of icons) {
    const buttons = r.locator('.rb-line').getByRole('button', { name, exact: true })
    if (isMobile && name !== icons[0]) await expect(buttons).toBeHidden()
    else await expect(buttons.filter({ visible: true })).toHaveCount(1)
  }
  const play = r.locator('.rb-line').getByRole('button', { name: icons[0] }).filter({ visible: true })
  await expect(play).toHaveClass(isMobile ? /rb-circle/ : /^ib glass$/)
})

test('other artists are named and link to their page', async ({ page }) => {
  const guest = { id: '00000000-0000-4000-8000-0000000000a2', name: 'Shore Club', favorited: false }
  const lead = harbour.artists[0]
  const releases = albums.map((a) => ({
    id: a.id, name: a.name, type: a.type, releaseYear: a.releaseYear, createdAt: a.createdAt, favorited: a.favorited,
    artists: a.id === harbour.id ? [lead, guest] : a.artists,
  }))
  await page.route(`**/api/artists/${artistId}`, (route) => route.fulfill({ json: { ...lead, releases, featuredIn: [], remixerIn: [], inCompilation: [] } }))
  await open(page)
  const line = release(page, harbour.name).locator('.rb-details')
  await expect(line).toHaveText(/^with Shore Club · 2023 · 3 tracks/)
  await line.getByRole('link', { name: 'Shore Club' }).click()
  await expect(page).toHaveURL(new RegExp(`/artists/${guest.id}$`))
})

test('grid: a cover opens the album, and back returns to the same place', async ({ page }) => {
  // A short window, so the covers scroll.
  await page.setViewportSize({ width: page.viewportSize()!.width, height: 480 })
  await open(page, 'grid')
  await page.getByRole('button', { name: 'Sort' }).click()
  await page.getByRole('menuitemradio', { name: 'Oldest' }).click()
  const content = page.locator('.content')
  await content.evaluate((el) => { el.scrollTop = 200 })
  await expect.poll(() => content.evaluate((el) => el.scrollTop)).toBe(200)
  // The hover scrolls the cover into view, as the click would.
  await cover(page, salt).hover()
  const at = await content.evaluate((el) => el.scrollTop)
  expect(at).toBeGreaterThan(0)
  await cover(page, salt).click()
  await expect(page).toHaveURL(new RegExp(`/albums/${salt.id}$`))
  await page.goBack()
  await expect(page).toHaveURL(new RegExp(`/artists/${artistId}$`))
  await expect(page.locator('.disco-all.grid .card b')).toHaveText([low.name, salt.name, harbour.name])
  await expect.poll(() => content.evaluate((el) => el.scrollTop)).toBe(at)
})

test('the chosen view is remembered', async ({ page }) => {
  await page.goto(`/artists/${artistId}`)
  await expect(page.locator('.release-block').first()).toBeVisible()
  await page.getByRole('button', { name: 'Grid' }).click()
  await expect(page.locator('.release-block')).toHaveCount(0)
  await page.reload()
  await expect(cover(page, low)).toBeVisible()
  await expect(page.locator('.release-block')).toHaveCount(0)
})

test('the releases load with one request, and the old Discography address opens the artist page', async ({ page }) => {
  const asked: string[] = []
  page.on('request', (r) => { const path = new URL(r.url()).pathname; if (path.startsWith('/api/a')) asked.push(path) })
  await page.addInitScript(() => localStorage.setItem('coral.artist.view', JSON.stringify('list')))
  await page.goto(`/artists/${artistId}/discography`)
  await expect(page).toHaveURL(new RegExp(`/artists/${artistId}$`))
  for (const a of [harbour, salt, low]) {
    await see(page, a.name)
    await expect(release(page, a.name).getByRole('listitem')).toHaveCount(3)
  }
  expect(asked.filter((p) => p.endsWith('/discography') && p.startsWith('/api/artists/'))).toEqual([`/api/artists/${artistId}/discography`])
  expect(asked.filter((p) => /^\/api\/albums\/[0-9a-f-]{36}$/.test(p))).toEqual([])
})

test('Up and Down move between the tracks of all releases', async ({ page, isMobile }) => {
  test.skip(isMobile, 'keys')
  await open(page)
  await release(page, harbour.name).locator('.tr').last().focus()
  await page.keyboard.press('ArrowDown')
  await expect(release(page, salt.name).locator('.tr').first()).toBeFocused()
  await page.keyboard.press('ArrowUp')
  await expect(release(page, harbour.name).locator('.tr').last()).toBeFocused()
})

test('grid: Tab reaches a cover, and Enter opens the album', async ({ page, isMobile }) => {
  test.skip(isMobile, 'keys')
  await open(page, 'grid')
  await cover(page, harbour).focus()
  await page.keyboard.press('Shift+Tab')
  await page.keyboard.press('Tab')
  await expect(cover(page, harbour)).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page).toHaveURL(new RegExp(`/albums/${harbour.id}$`))
})

test('grid: a long type shows two rows and See all, which picks its pill', async ({ page, isMobile }) => {
  const singles = Array.from({ length: 24 }, (_, i) => ({
    id: `00000000-0000-4000-8000-0000005${String(i).padStart(7, '0')}`, name: `Single ${i + 1}`, artists: low.artists, type: 'Single',
    releaseYear: 2000 + i, createdAt: low.createdAt, favorited: false, trackCount: 1,
  }))
  const releases = [...albums.map((a) => ({ ...a, tracks: undefined, genres: undefined })), ...singles]
  await page.route(`**/api/artists/${artistId}`, (route) => route.fulfill({ json: { ...low.artists[0], favorited: false, releases, featuredIn: [], remixerIn: [], inCompilation: [] } }))
  await open(page, 'grid')
  const type = page.locator('.disco-type', { has: page.getByRole('heading', { name: 'Singles' }) })
  const shown = await type.locator('.card').count()
  expect(shown).toBeLessThan(24)
  // Big screens: exactly two full rows of covers above See all.
  if (!isMobile) {
    const tops = await type.locator('.card').evaluateAll((cards) => cards.map((c) => Math.round(c.getBoundingClientRect().top)))
    const rows = [...new Set(tops)]
    expect(rows).toHaveLength(2)
    expect(tops.filter((t) => t === rows[1])).toHaveLength(tops.filter((t) => t === rows[0]).length)
  }
  await type.getByRole('button', { name: 'See all' }).click()
  await expect(page.getByRole('button', { name: 'Singles', exact: true })).toHaveAttribute('aria-pressed', 'true')
  await expect(page.locator('.disco-type .card')).toHaveCount(24)
  await expect(page.getByRole('heading', { name: 'Albums' })).toHaveCount(0)
})

test('the album page\'s See discography opens the artist page at Discography', async ({ page, isMobile }) => {
  await page.setViewportSize({ width: page.viewportSize()!.width, height: 600 })
  await page.goto(`/albums/${salt.id}`)
  await page.getByRole('link', { name: 'See discography' }).click()
  await expect(page).toHaveURL(new RegExp(`/artists/${artistId}#discography$`))
  // The Discography heading (phones: the bar) is at the top, under the top bar.
  const top = page.locator(isMobile ? '.disco-bar' : '.disco-all > .h2')
  await expect.poll(async () => (await top.boundingBox())!.y).toBeLessThan(isMobile ? 80 : 140)
})

test('the artist menu has no Discography item', async ({ page }) => {
  await open(page)
  await page.locator('.artist-hero').getByRole('button', { name: /More/ }).click()
  await expect(page.getByRole('menuitem', { name: 'Play next' })).toBeVisible()
  await expect(page.getByRole('menuitem', { name: 'Discography' })).toHaveCount(0)
})

test('phones: the header stands at the left', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'phones')
  await open(page)
  const left = async (selector: string) => (await page.locator(selector).first().boundingBox())!.x
  const hero = await left('.artist-hero')
  for (const selector of ['.artist-hero h1', '.artist-hero .details', '.artist-hero .buttons > *']) expect(Math.abs(await left(selector) - hero)).toBeLessThan(2)
})

test('a server without the discography request loads each album on its own', async ({ page }) => {
  await page.route('**/api/artists/*/discography*', (route) => route.fulfill({ status: 404, json: { error: 'Not found' } }))
  await open(page)
  for (const a of [harbour, salt]) {
    await see(page, a.name)
    await expect(release(page, a.name).getByRole('listitem')).toHaveCount(3)
  }
})

/**
 * 300 releases (100 albums, 100 EPs, 100 singles) of 10 tracks each, every 7th on two discs, answered as the server
 * pages them. `failing` makes the discography and album requests fail with a 500 while it is true.
 */
async function bigArtist(page: Page) {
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

test('300 releases: only the near ones load, the end is reached, and a pill keeps the bar in place', async ({ page }) => {
  const { big, asked } = await bigArtist(page)
  await open(page)
  await expect(release(page, big[0].name).getByRole('listitem')).toHaveCount(10)
  await expect.poll(() => asked.length).toBeGreaterThan(0)
  expect(Math.max(...asked)).toBeLessThan(60)

  const content = page.locator('.content')
  // Scrolled into the albums: the bar is stuck, and the top bar above it is solid.
  await content.evaluate((el) => { el.scrollTop = 6000 })
  await expect(page.locator('.disco-bar')).toHaveClass(/stuck/)
  // The top bar is the ground colour, with no frosted glass, and what shows there is the top bar, never a track.
  const solidTopBar = () => page.locator('.topbar').evaluate((el) => {
    const probe = document.createElement('div')
    probe.style.background = 'var(--ground)'
    el.append(probe)
    const ground = getComputedStyle(probe).backgroundColor
    probe.remove()
    const style = getComputedStyle(el)
    const box = el.getBoundingClientRect()
    const hit = document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2)
    return { background: style.backgroundColor, ground, filter: style.backdropFilter, track: !!hit?.closest('.tr, .release-block') }
  })
  // Polled: the top bar's colour has a short transition.
  await expect.poll(async () => { const t = await solidTopBar(); return t.background === t.ground }).toBe(true)
  const topbar = await solidTopBar()
  expect(topbar.filter).toBe('none')
  expect(topbar.track).toBe(false)
  const bar = await page.locator('.disco-bar').boundingBox()
  await page.getByRole('button', { name: 'EPs', exact: true }).click()
  await expect(page.locator('.release-block h3').first()).toHaveText(big[100].name)
  // The bar stays where it was, stuck, with the first EP under it.
  await expect.poll(async () => (await page.locator('.disco-bar').boundingBox())!.y).toBeCloseTo(bar!.y, 0)
  await expect(page.locator('.disco-bar')).toHaveClass(/stuck/)
  await expect(release(page, big[100].name).getByRole('listitem')).toHaveCount(10)

  // The end of the list: its last release loads too.
  await page.getByRole('button', { name: 'All', exact: true }).click()
  await content.evaluate((el) => { el.scrollTop = el.scrollHeight })
  await expect(release(page, big[299].name).getByRole('listitem')).toHaveCount(10)
  expect(asked).toContain(280)
})

test('300 releases on a phone: the pills never cover a heading', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'phones')
  await bigArtist(page)
  await open(page, 'grid')
  const content = page.locator('.content')
  for (const top of [0, 400, 1200]) {
    await content.evaluate((el, y) => { el.scrollTop = y }, top)
    const bar = (await page.locator('.disco-bar').boundingBox())!
    for (const h of await page.locator('.disco-type > .h3').all()) {
      const box = await h.boundingBox()
      if (box && box.y + box.height > bar.y && box.y < bar.y + bar.height) expect(box.y).toBeGreaterThanOrEqual(bar.y + bar.height - 1)
    }
  }
})

test('a content column 420 wide: the list fits, and the grid has one column', async ({ page, isMobile }) => {
  test.skip(isMobile, 'dragged bars are for big screens')
  // The widest sidebar and Up next on a 1400 window leave the content its 420.
  await page.setViewportSize({ width: 1400, height: 800 })
  await page.addInitScript(() => { localStorage.setItem('coral.sideWidth', '420'); localStorage.setItem('coral.panelWidth', '560') })
  await open(page)
  await release(page, harbour.name).getByRole('button', { name: `Play ${harbour.name}` }).filter({ visible: true }).click()
  await page.getByRole('region', { name: 'Player' }).filter({ visible: true }).getByRole('button', { name: /^Up next/ }).click()
  await expect(page.locator('.np')).toBeVisible()
  const content = page.locator('.content')
  await expect.poll(() => content.evaluate((el) => el.getBoundingClientRect().width)).toBeLessThan(440)
  expect(await content.evaluate((el) => el.getBoundingClientRect().width)).toBeGreaterThanOrEqual(420)
  const fits = () => content.evaluate((el) => el.scrollWidth <= el.clientWidth)
  await expect(release(page, harbour.name).getByRole('listitem').first()).toBeVisible()
  expect(await fits()).toBe(true)
  await page.getByRole('button', { name: 'Grid' }).click()
  const cards = page.locator('.disco-all.grid .card')
  await expect(cards).toHaveCount(3)
  const [a, b] = await Promise.all([cards.nth(0).boundingBox(), cards.nth(1).boundingBox()])
  expect(b!.y).toBeGreaterThan(a!.y)
  expect(await fits()).toBe(true)
})

test('300 releases: a release out of reach is as tall as when it is drawn, so nothing moves', async ({ page }) => {
  const { big } = await bigArtist(page)
  await open(page)
  const content = page.locator('.content')
  // Far down: one box each, with the height of the drawn release (one disc, and two discs).
  for (const r of [big[60], big[59]]) {
    await expect(release(page, r.name)).toHaveClass(/far/)
    const far = await release(page, r.name).evaluate((el) => el.getBoundingClientRect().height)
    await see(page, r.name)
    await expect(release(page, r.name).getByRole('listitem')).toHaveCount(10)
    const drawn = await release(page, r.name).evaluate((el) => el.getBoundingClientRect().height)
    expect(drawn).toBe(far)
    await content.evaluate((el) => { el.scrollTop = 0 })
  }
})

test('300 releases: back from an album finds the same release at the same place', async ({ page }) => {
  await page.setViewportSize({ width: page.viewportSize()!.width, height: 844 })
  const { big } = await bigArtist(page)
  await open(page)
  const content = page.locator('.content')
  for (const y of [15000, 40000]) {
    await content.evaluate((el, at) => { el.scrollTop = at }, y)
    // The release whose line is on screen, and where.
    const line = page.locator('.release-block:not(.far) .rb-line').filter({ visible: true })
    await expect(line.first()).toBeVisible()
    const at = await page.evaluate(() => {
      const top = document.querySelector('.content')!.getBoundingClientRect().top + 200
      const lines = Array.from(document.querySelectorAll('.release-block:not(.far) .rb-line')).filter((l) => l.getBoundingClientRect().top > top)
      const l = lines[0]
      return { name: l.closest('section')!.getAttribute('aria-label')!, y: l.getBoundingClientRect().top }
    })
    await release(page, at.name).locator('h3 a').click()
    await expect(page).toHaveURL(/\/albums\//)
    await page.goBack()
    await expect(release(page, at.name).locator('.rb-line')).toBeVisible()
    await expect.poll(async () => Math.round((await release(page, at.name).locator('.rb-line').boundingBox())!.y)).toBe(Math.round(at.y))
    expect(big.some((r) => r.name === at.name)).toBe(true)
  }
})

test('300 releases: tracks load well before they come on screen', async ({ page }) => {
  const { big } = await bigArtist(page)
  // How far below the window the page's first release was when the page was asked for.
  const below: number[] = []
  await page.route(`**/api/artists/${artistId}/discography*`, async (route) => {
    const offset = Number(new URL(route.request().url()).searchParams.get('offset'))
    if (offset > 0) {
      below.push(await page.evaluate((name) => {
        const el = document.querySelector(`section[aria-label="${name}"]`)
        return el ? el.getBoundingClientRect().top - window.innerHeight : -1
      }, big[offset].name))
    }
    await route.fallback()
  })
  await open(page)
  const content = page.locator('.content')
  for (let y = 0; y < 30000; y += 400) {
    await content.evaluate((el, at) => { el.scrollTop = at }, y)
    await page.evaluate(() => new Promise(requestAnimationFrame))
  }
  await expect.poll(() => below.length).toBeGreaterThanOrEqual(2)
  for (const b of below) expect(b).toBeGreaterThan(1200)
})

test('300 releases: a release that fails says so, Try again loads it, and one failure keeps the pages', async ({ page }) => {
  const { big, state } = await bigArtist(page)
  await open(page)
  await expect(release(page, big[0].name).getByRole('listitem')).toHaveCount(10)
  state.failing = true
  await see(page, big[22].name)
  const r = release(page, big[22].name)
  await expect(r.getByRole('alert')).toBeVisible()
  await expect(r.getByRole('button', { name: `Play ${big[22].name}` }).filter({ visible: true })).toBeEnabled()
  state.failing = false
  await r.getByRole('button', { name: 'Try again' }).click()
  await expect(r.getByRole('listitem')).toHaveCount(10)
  await expect(r.getByRole('alert')).toHaveCount(0)
  // Paged loading goes on: the next pages are one request each, with no album requests.
  const albums = state.albums
  const pages = state.asked.length
  await see(page, big[45].name)
  await expect(release(page, big[45].name).getByRole('listitem')).toHaveCount(10)
  expect(state.asked.length).toBeGreaterThan(pages)
  expect(state.albums).toBe(albums)
})

test('Up between the tracks keeps the focused row clear of the bars', async ({ page, isMobile }) => {
  test.skip(isMobile, 'keys')
  const { big } = await bigArtist(page)
  await open(page)
  await see(page, big[8].name)
  await release(page, big[8].name).locator('.tr').last().focus()
  for (let i = 0; i < 40; i++) {
    await page.keyboard.press('ArrowUp')
    const box = (await page.locator('.tr:focus').boundingBox())!
    // Under the top bar (64), the bar (56) and the small bar (64).
    expect(box.y, `press ${i + 1}`).toBeGreaterThanOrEqual(184 - 1)
  }
})

test('an artist with no releases of their own plays what the page shows', async ({ page }) => {
  await page.route(`**/api/artists/${artistId}`, (route) => route.fulfill({
    json: { ...low.artists[0], favorited: false, releases: [], featuredIn: [low, salt].map((a) => ({ ...a, tracks: undefined })), remixerIn: [], inCompilation: [] },
  }))
  await open(page)
  await page.locator('.artist-hero').getByRole('button', { name: 'Play', exact: true }).click()
  await expect(page.locator('.release-block .tr.playing')).toHaveCount(1)
})

