import { expect, real, test } from './mock-api.ts'

// A term with results: in the fake library (mock-api.ts), or in the coral service's music.
const term = real ? 'hybrid' : 'tide'

// Below 1024 the rail replaces the sidebar and the page shows its own field. Each width has exactly one field.
test('Search has one field at every width', async ({ page }) => {
  for (const width of [390, 834, 1023, 1024, 1280]) {
    await page.setViewportSize({ width, height: 800 })
    await page.goto('/search')
    const field = page.getByRole('searchbox', { name: 'Search' }).filter({ visible: true })
    await expect(field, `${width} px`).toHaveCount(1)
    // The page's field takes the focus where it shows. The sidebar's field is not focused on open.
    if (width < 1024) await expect(field, `${width} px`).toBeFocused()
    await field.fill(term)
    await expect(page.getByRole('heading', { name: 'Top result' }), `${width} px`).toBeVisible()
  }
})

// Each key navigates. A key that comes before the new URL has rendered must still keep its letter.
test('fast typing keeps every letter', async ({ page, isMobile }) => {
  await page.goto('/')
  await expect(page.locator('.cards .card').first()).toBeVisible()
  // Desktop types into the sidebar's field. The phone has no field on Home: its search circle opens the page's field.
  if (isMobile) await page.getByRole('link', { name: 'Search' }).filter({ visible: true }).click()
  const field = page.getByRole('searchbox', { name: 'Search' }).filter({ visible: true })
  await expect(field).toHaveCount(1)
  await field.pressSequentially('hybrid minds')
  await expect(field).toHaveValue('hybrid minds')
  await expect(page).toHaveURL(/[?&]q=hybrid(\+|%20)minds(&|$)/)
  // Back goes to Home: the sidebar's field empties, the page's field goes away. Forward brings the text back.
  await page.goBack()
  await expect(page).toHaveTitle('Home · Coral')
  if (isMobile) await expect(field).toHaveCount(0); else await expect(field).toHaveValue('')
  await page.goForward()
  await expect(field).toHaveValue('hybrid minds')
})

// The clear button and a link to /search?q=… set the field.
test('clear and links set the field', async ({ page }) => {
  await page.goto(`/search?q=${term}`)
  const field = page.getByRole('searchbox', { name: 'Search' }).filter({ visible: true })
  await expect(field).toHaveValue(term)
  await expect(page.getByRole('heading', { name: 'Top result' })).toBeVisible()
  await page.getByRole('button', { name: 'Clear search' }).filter({ visible: true }).click()
  await expect(field).toHaveValue('')
  await expect(page).toHaveURL(/\/search$/)
  await expect(field).toBeFocused()
})

// Terms whose Top result is a track, an album and an artist: in the fake library, or in the coral service's music.
const top = real
  ? { track: ['love', 'Love Somebody'], album: 'light', artist: 'hybrid' }
  : { track: ['low tide 2', 'Low Tide 2'], album: 'salt', artist: 'tidal' }

// A track Top result plays that track and stays on Search, as on iOS. Enter and Space play it too.
test('a track Top result plays', async ({ page }) => {
  const [term, title] = top.track
  await page.goto(`/search?q=${encodeURIComponent(term)}`)
  const card = page.getByRole('button', { name: `Top result: ${title}, Track` })
  await expect(card).toBeVisible()
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await card.click()
  await expect(player.getByRole('button', { name: 'Pause' })).toBeVisible()
  await expect(player).toContainText(title)
  await expect(page).toHaveURL(/\/search\?q=/)
  for (const key of ['Enter', 'Space']) {
    await player.getByRole('button', { name: 'Pause' }).click()
    await expect(player.getByRole('button', { name: 'Play', exact: true })).toBeVisible()
    await card.focus()
    await card.press(key)
    await expect(player.getByRole('button', { name: 'Pause' }), key).toBeVisible()
    await expect(page).toHaveURL(/\/search\?q=/)
  }
})

// An album or artist Top result opens its page.
test('an album or artist Top result opens its page', async ({ page }) => {
  for (const [term, path] of [[top.album, 'albums'], [top.artist, 'artists']]) {
    await page.goto(`/search?q=${encodeURIComponent(term)}`)
    await page.locator('a.top-result').click()
    await expect(page, term).toHaveURL(new RegExp(`/${path}/[\\w-]+$`))
  }
})
