import { albums, expect, real, test } from './mock-api.ts'

// Four-digit track numbers fit the number column (40 px), on a phone and on a desktop.

test.beforeEach(() => test.skip(real, 'the fake library has the numbers'))

test('a four-digit track number fits its column', async ({ page }) => {
  const album = { ...albums[2], tracks: albums[2].tracks!.map((t, i) => ({ ...t, trackNumber: 1001 + i })) }
  // Routed after the mock's routes, so this answer wins
  await page.route((u) => u.pathname === `/api/albums/${album.id}`, (r) => r.fulfill({ json: album }))
  await page.goto(`/albums/${album.id}`)

  const number = page.getByRole('listitem', { name: 'Harbour Lights 3', exact: true }).locator('.n .idx')
  await expect(number).toHaveText('1003')
  const fits = await number.evaluate((idx) => {
    const cell = idx.closest('.n')!.getBoundingClientRect()
    const text = idx.getBoundingClientRect()
    return text.left >= cell.left && text.right <= cell.right
  })
  expect(fits).toBe(true)
})
