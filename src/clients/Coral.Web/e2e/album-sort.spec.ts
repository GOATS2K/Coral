import { albums, expect, real, test } from './mock-api.ts'

test.skip(real, 'needs the mocked albums')

test('Albums by Recently modified: newest first, equal dates by title, and a reload keeps it', async ({ page, errors }) => {
  const [lowTide, saltMarsh, harbour] = albums
  // Harbour Lights was added last, and its files are the oldest. The other two changed in the same second.
  const dates = { [lowTide.id]: '2026-12-20T10:00:00.5Z', [saltMarsh.id]: '2026-12-20T10:00:00Z', [harbour.id]: '2020-01-01T10:00:00Z' }
  await page.route('**/api/albums/all', async (route) => {
    const answer = albums.map((a) => ({ ...a, tracks: undefined, modifiedAt: dates[a.id] }))
    await route.fulfill({ json: answer.reverse() })
  })
  await page.goto('/albums')
  const names = page.locator('.cards .card b')
  await expect(names).toHaveText([harbour.name, saltMarsh.name, lowTide.name])
  await page.getByRole('button', { name: 'Sort' }).click()
  await page.getByRole('menuitemradio', { name: 'Recently modified' }).click()
  await expect(names).toHaveText([lowTide.name, saltMarsh.name, harbour.name])
  await page.reload()
  await expect(names).toHaveText([lowTide.name, saltMarsh.name, harbour.name])
  expect(errors).toEqual([])
})

test('albums keep their place in Recently modified when a scan adds a new one', async ({ page }) => {
  const [lowTide, saltMarsh, harbour] = albums
  const dates = { [lowTide.id]: '2026-12-20T10:00:00Z', [saltMarsh.id]: '2026-12-18T10:00:00Z', [harbour.id]: '2020-01-01T10:00:00Z' }
  await page.route('**/api/albums/all', (route) => route.fulfill({ json: albums.map((a) => ({ ...a, tracks: undefined, modifiedAt: dates[a.id] })) }))
  await page.addInitScript(() => localStorage.setItem('coral.albums.sort', '"modified"'))
  await page.goto('/albums')
  const names = page.locator('.cards .card b')
  await expect(names).toHaveText([lowTide.name, saltMarsh.name, harbour.name])
  // Another page's answer: the album known without its date, and a new one added between the other two
  await page.evaluate(async (list) => {
    const lib = await import('/src/lib/albums.ts') as unknown as { rememberAlbums: (albums: unknown[]) => void }
    lib.rememberAlbums(list)
  },
    [{ ...lowTide, modifiedAt: null }, { ...saltMarsh, id: '00000000-0000-4000-8000-000000000199', name: 'New Moon', createdAt: '2026-12-19T10:00:00Z' }])
  await expect(names).toHaveText([lowTide.name, 'New Moon', saltMarsh.name, harbour.name])
})
