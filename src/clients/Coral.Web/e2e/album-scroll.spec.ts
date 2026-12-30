import { albums, expect, real, test } from './mock-api.ts'

// Scrolling arrows on "Sonically similar" in Album view when cards overflow (desktop/tablet; hidden on phones).

test.beforeEach(() => test.skip(real, 'uses mocked recommendations and artist releases'))

function makeExtraAlbums(prefix: string, count: number) {
  return Array.from({ length: count }, (_, i) => ({
    ...albums[1],
    id: `00000000-0000-4000-8000-000000${prefix}${String(i + 1).padStart(6, '0')}`,
    name: `${prefix} Release ${i + 1}`,
  }))
}

test('shows scrolling arrows on Sonically similar when cards overflow, hides on phones and More by', async ({ page }) => {
  const album = albums[0]
  const similar = makeExtraAlbums('sim', 6)
  const more = makeExtraAlbums('mor', 4)
  const artist = { ...album.artists[0], releases: [album, ...more], featuredIn: [], remixerIn: [], inCompilation: [] }

  await page.route((u) => u.pathname === `/api/albums/${album.id}/recommendations`, (r) =>
    r.fulfill({ json: similar.map((a) => ({ album: a, similarity: 0.9 })) }))
  await page.route((u) => u.pathname === `/api/artists/${artist.id}`, (r) => r.fulfill({ json: artist }))

  // Narrow desktop/tablet width (780px): 3 cards fit, so 6-item "Sonically similar" overflows.
  await page.setViewportSize({ width: 780, height: 800 })
  await page.goto(`/albums/${album.id}`)

  const section = page.locator('section.section', { has: page.getByRole('heading', { name: 'Sonically similar' }) })
  const row = section.locator('.cards.scroll-row')
  const left = page.getByRole('button', { name: 'Scroll Sonically similar left' })
  const right = page.getByRole('button', { name: 'Scroll Sonically similar right' })
  await expect(left).toBeVisible()
  await expect(right).toBeVisible()
  await expect(left).toBeDisabled()
  await expect(right).toBeEnabled()

  // "More by" stays a static row with no scroll arrows.
  await expect(page.getByRole('button', { name: `Scroll More by ${artist.name} right` })).toHaveCount(0)

  // Click right: scrolls forward, enabling left arrow.
  await right.click()
  await expect(left).toBeEnabled()
  await expect.poll(() => row.evaluate((el) => el.scrollLeft)).toBeGreaterThan(0)

  // Click left: scrolls back to start, disabling left arrow again.
  await left.click()
  await expect(left).toBeDisabled()
  await expect.poll(() => row.evaluate((el) => el.scrollLeft)).toBe(0)

  // Phone width (<768px): arrows hide because users swipe.
  await page.setViewportSize({ width: 390, height: 800 })
  await expect(left).toBeHidden()
  await expect(right).toBeHidden()

  // Wide viewport (1600px): all 6 cards fit, so arrows are not rendered.
  await page.setViewportSize({ width: 1600, height: 800 })
  await expect(right).toHaveCount(0)
})
