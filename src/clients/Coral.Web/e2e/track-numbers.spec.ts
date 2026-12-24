import { albums, expect, real, test } from './mock-api.ts'

// Four-digit track numbers keep the 24 px number column, so titles stay where they are. The number is a little
// smaller and grows to the left, inside its row. On a phone and on a desktop.

test.beforeEach(() => test.skip(real, 'the fake library has the numbers'))

test('a four-digit track number grows to the left of its column', async ({ page }) => {
  const album = { ...albums[2], tracks: albums[2].tracks.map((t, i) => ({ ...t, trackNumber: 1001 + i })) }
  // Routed after the mock's routes, so this answer wins
  await page.route((u) => u.pathname === `/api/albums/${album.id}`, (r) => r.fulfill({ json: album }))
  await page.goto(`/albums/${album.id}`)

  const number = page.getByRole('listitem', { name: 'Harbour Lights 3', exact: true }).locator('.n .idx')
  await expect(number).toHaveText('1003')
  const box = await number.evaluate((idx) => {
    const row = idx.closest('.tr')!.getBoundingClientRect()
    const cell = idx.closest('.n')!.getBoundingClientRect()
    const text = idx.getBoundingClientRect()
    return { cell: cell.width, inRow: text.left >= row.left, right: Math.abs(text.right - cell.right) < 0.5 }
  })
  expect(box).toEqual({ cell: 24, inRow: true, right: true })
})
