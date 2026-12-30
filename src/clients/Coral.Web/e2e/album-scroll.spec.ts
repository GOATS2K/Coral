import { albums, expect, real, test } from './mock-api.ts'

// Scrolling arrows on "Sonically similar" and "More by" in Album view when cards overflow.

test.beforeEach(() => test.skip(real, 'uses mocked recommendations and artist releases'))

function makeExtraAlbums(prefix: string, count: number) {
  return Array.from({ length: count }, (_, i) => ({
    ...albums[1],
    id: `00000000-0000-4000-8000-000000${prefix}${String(i + 1).padStart(6, '0')}`,
    name: `${prefix} Release ${i + 1}`,
  }))
}

test('shows scrolling arrows when cards overflow and scrolls both directions', async ({ page }) => {
  const album = albums[0]
  const similar = makeExtraAlbums('sim', 6)
  const more = makeExtraAlbums('mor', 4)
  const artist = { ...album.artists[0], releases: [album, ...more], featuredIn: [], remixerIn: [], inCompilation: [] }

  await page.route((u) => u.pathname === `/api/albums/${album.id}/recommendations`, (r) =>
    r.fulfill({ json: similar.map((a) => ({ album: a, similarity: 0.9 })) }))
  await page.route((u) => u.pathname === `/api/artists/${artist.id}`, (r) => r.fulfill({ json: artist }))

  // Narrow desktop width (780px): 3 cards fit, so both 6-item "Sonically similar" and 4-item "More by" overflow.
  await page.setViewportSize({ width: 780, height: 800 })
  await page.goto(`/albums/${album.id}`)

  for (const title of ['Sonically similar', `More by ${artist.name}`]) {
    const section = page.locator('section.section', { has: page.getByRole('heading', { name: title }) })
    const row = section.locator('.cards.scroll-row')
    const left = page.getByRole('button', { name: `Scroll ${title} left` })
    const right = page.getByRole('button', { name: `Scroll ${title} right` })
    await expect(left).toBeVisible()
    await expect(right).toBeVisible()
    await expect(left).toBeDisabled()
    await expect(right).toBeEnabled()

    // Click right: scrolls forward, enabling left arrow.
    await right.click()
    await expect(left).toBeEnabled()
    await expect.poll(() => row.evaluate((el) => el.scrollLeft)).toBeGreaterThan(0)

    // Click left: scrolls back to start, disabling left arrow again.
    await left.click()
    await expect(left).toBeDisabled()
    await expect.poll(() => row.evaluate((el) => el.scrollLeft)).toBe(0)
  }

  // Wide viewport (1600px): 4-item "More by" fits in one row so its arrows hide, while 6-item "Sonically similar" still fits or hides accordingly.
  await page.setViewportSize({ width: 1600, height: 800 })
  await expect(page.getByRole('button', { name: `Scroll More by ${artist.name} right` })).toHaveCount(0)
})
