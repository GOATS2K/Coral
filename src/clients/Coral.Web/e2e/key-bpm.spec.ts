import type { Locator, Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// Key and BPM: the Settings switches and notation, the columns on wide track rows, and Track details.
// Low Tide 1 has a tag key (8A, A minor), 174 BPM and mood; Low Tide 2 an estimated key (3B, Db major) and BPM (128);
// Low Tide 3 nothing.

const lowTide = `/albums/${albums[0].id}`
const row = (page: Page, n: number) => page.getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
const cells = (r: Locator) => ({ key: r.locator('.k'), bpm: r.locator('.bpm') })

test.beforeEach(() => test.skip(real, 'the fake library has the musical data'))

async function setting(page: Page, name: 'Show key' | 'Show BPM', on: boolean) {
  const toggle = page.getByRole('switch', { name })
  await expect(toggle).toHaveAttribute('aria-checked', String(!on))
  await toggle.click()
  await expect(toggle).toHaveAttribute('aria-checked', String(on))
}

async function notation(page: Page, name: 'Camelot' | 'Traditional') {
  const item = page.getByRole('menuitemradio', { name: new RegExp(`^${name}`) })
  const button = page.getByRole('button', { name: /^Key notation/ })
  // Opening and picking again when needed: a scroll (scrolling the button or the item into view, on a slow machine
  // even after the menu is open) closes the menu (MenuHost), so the item can go away before the click lands.
  // Picking the same notation twice is harmless.
  await expect(async () => {
    if (!await item.isVisible()) await button.click()
    await item.click({ timeout: 1000 })
    await expect(button).toContainText(name, { timeout: 1000 })
  }).toPass()
}

test('rows show no key or BPM by default', async ({ page }) => {
  await page.goto(lowTide)
  await expect(row(page, 1)).toBeVisible()
  await expect(page.locator('.tr .k, .tr .bpm')).toHaveCount(0)
  await page.goto('/settings')
  await expect(page.getByRole('switch', { name: 'Show key' })).toHaveAttribute('aria-checked', 'false')
  await expect(page.getByRole('switch', { name: 'Show BPM' })).toHaveAttribute('aria-checked', 'false')
  await expect(page.getByRole('button', { name: /^Key notation/ })).toContainText('Camelot')
})

test('the switches and notation change every row and are kept after a reload', async ({ page, isMobile }) => {
  // Many pages and two reloads: on a busy machine this takes longer than the default 30 s.
  test.slow()
  await page.goto('/settings')
  await setting(page, 'Show key', true)
  await setting(page, 'Show BPM', true)

  await page.goto(lowTide)
  const [one, two, three] = [cells(row(page, 1)), cells(row(page, 2)), cells(row(page, 3))]
  if (isMobile) {
    // Phone rows leave both out, with the switches on.
    await expect(row(page, 1)).toBeVisible()
    await expect(one.key).toBeHidden()
    await expect(one.bpm).toBeHidden()
  } else {
    await expect(one.key).toHaveText('8A')
    await expect(one.bpm).toHaveText('174 BPM')
    await expect(two.key).toHaveText('≈ 3B')
    await expect(two.bpm).toHaveText('≈ 128 BPM')
    // A track with no key or BPM: empty cells, the title and duration as always.
    await expect(three.key).toHaveText('')
    await expect(three.bpm).toHaveText('')
    await expect(row(page, 3)).toContainText('Low Tide 3')
    await expect(row(page, 3).locator('.d')).toHaveText('0:04')
  }
  // Screen readers hear what is shown, before the menu hint.
  await expect(row(page, 1)).toHaveAttribute('aria-description', 'Key 8A. 174 BPM. Actions: Shift+F10')
  await expect(row(page, 2)).toHaveAttribute('aria-description', 'Estimated key 3B. Estimated 128 BPM. Actions: Shift+F10')
  await expect(row(page, 3)).toHaveAttribute('aria-description', 'Actions: Shift+F10')

  await page.goto('/settings')
  await notation(page, 'Traditional')
  await page.goBack()
  if (!isMobile) {
    await expect(one.key).toHaveText('A minor')
    await expect(two.key).toHaveText('≈ Db major')
  }
  await expect(row(page, 1)).toHaveAttribute('aria-description', 'Key A minor. 174 BPM. Actions: Shift+F10')

  await page.reload()
  if (!isMobile) await expect(one.key).toHaveText('A minor')
  await expect(row(page, 2)).toHaveAttribute('aria-description', 'Estimated key Db major. Estimated 128 BPM. Actions: Shift+F10')
  await page.goto('/settings')
  await expect(page.getByRole('switch', { name: 'Show key' })).toHaveAttribute('aria-checked', 'true')
  await expect(page.getByRole('switch', { name: 'Show BPM' })).toHaveAttribute('aria-checked', 'true')
  await expect(page.getByRole('button', { name: /^Key notation/ })).toContainText('Traditional')

  // Each switch takes its column away again.
  await setting(page, 'Show key', false)
  await setting(page, 'Show BPM', false)
  await page.goto(lowTide)
  await expect(row(page, 1)).toBeVisible()
  await expect(page.locator('.tr .k, .tr .bpm')).toHaveCount(0)
  await expect(row(page, 1)).toHaveAttribute('aria-description', 'Actions: Shift+F10')
})

async function openDetails(page: Page, n: number, isMobile: boolean) {
  const r = row(page, n)
  const item = page.getByRole('menuitem', { name: 'Track details' })
  await expect(async () => {
    if (!await item.isVisible()) {
      if (isMobile) await r.getByRole('button', { name: `More options for Low Tide ${n}` }).click()
      else await r.click({ button: 'right' })
    }
    await expect(item).toBeVisible({ timeout: 1000 })
  }).toPass()
  await item.click()
  const dialog = page.getByRole('dialog', { name: 'Track details' })
  await expect(dialog).toBeVisible()
  return dialog
}

/** The File section's rows, last in Track details (see track-file.spec.ts). */
const file = ['Format', 'Bitrate', 'Sample rate', 'Channels', 'Size', 'Filename', 'Folder']

test('Track details shows key, BPM, mood, valence and energy, and closes with the X or Esc', async ({ page, isMobile }) => {
  await page.goto(lowTide)
  const dialog = await openDetails(page, 1, isMobile)
  await expect(dialog).toContainText('Low Tide 1')
  await expect(dialog.locator('.td-row').filter({ hasText: 'Key' })).toContainText('8A · A minor')
  await expect(dialog.locator('.td-row').filter({ hasText: 'BPM' })).toContainText('174')
  await expect(dialog.locator('.td-row').filter({ hasText: 'Aggressive' })).toContainText('42%')
  await expect(dialog.locator('.td-row').filter({ hasText: 'Relaxed' })).toContainText('96%')
  await expect(dialog.locator('.td-row').filter({ hasText: 'Happy' })).toContainText('66%')
  // Valence and energy run 1 to 9: shown as their place on that scale, after the moods.
  await expect(dialog.locator('.td-row').filter({ hasText: 'Valence' })).toContainText('68%')
  await expect(dialog.locator('.td-row').filter({ hasText: 'Energy' })).toContainText('26%')
  await expect(dialog.locator('.td-row dt')).toHaveText(['Key', 'BPM', 'Aggressive', 'Relaxed', 'Happy', 'Valence', 'Energy', ...file])
  // Focus starts on the X. Opened with a click or a tap, it draws no focus ring (no :focus-visible).
  const close = dialog.getByRole('button', { name: 'Close' })
  await expect(close).toBeFocused()
  await expect(close).toHaveCSS('outline-style', 'none')
  await close.click()
  await expect(dialog).toBeHidden()

  // An estimated key and BPM, no mood and imported valence and energy; the chosen notation comes first.
  await page.evaluate(() => localStorage.setItem('coral.keyNotation', '"traditional"'))
  await page.reload()
  const estimated = await openDetails(page, 2, isMobile)
  await expect(estimated.locator('.td-row').filter({ hasText: 'Key' })).toContainText('≈ Db major · 3B')
  await expect(estimated).toContainText('≈ Estimated by Coral.')
  await expect(estimated.locator('.td-row').filter({ hasText: 'BPM' })).toContainText('≈ 128')
  // Valence above 9 fills the meter; energy 1 is empty.
  await expect(estimated.locator('.td-row dt')).toHaveText(['Key', 'BPM', 'Valence', 'Energy', ...file])
  await expect(estimated.locator('.td-row').filter({ hasText: 'Valence' })).toContainText('100%')
  await expect(estimated.locator('.td-row').filter({ hasText: 'Energy' })).toContainText('0%')
  await expect(estimated).not.toContainText('Not analysed yet.')
  await page.keyboard.press('Escape')
  await expect(estimated).toBeHidden()

  // Nothing known.
  const bare = await openDetails(page, 3, isMobile)
  await expect(bare.locator('.td-row').filter({ hasText: 'Key' })).toContainText('Unknown')
  await expect(bare.locator('.td-row').filter({ hasText: 'BPM' })).toContainText('Unknown')
  await expect(bare).toContainText('Not analysed yet.')
  await expect(bare.locator('.td-row dt')).toHaveText(['Key', 'BPM', ...file])
  await expect(bare).not.toContainText('Estimated')
})

/**
 * Opens a menu with `open` (again when the scroll into view closed it, as in openDetails) and waits for an item.
 */
async function openMenu(page: Page, open: () => Promise<void>, item: string) {
  const entry = page.getByRole('menuitem', { name: item })
  await expect(async () => {
    if (!await entry.isVisible()) await open()
    await expect(entry).toBeVisible({ timeout: 1000 })
  }).toPass()
  return entry
}

/** A row's menu: its ··· on a phone, a right click on a desktop (the ··· shows on hover there). */
const rowMenu = (page: Page, n: number, isMobile: boolean) => async () => {
  const r = row(page, n)
  if (isMobile) await r.getByRole('button', { name: `More options for Low Tide ${n}` }).click()
  else await r.click({ button: 'right' })
}

const albumMenu = (page: Page) => () => page.getByRole('button', { name: 'More options', exact: true }).click()

test('an admin analyses a track and an album again', async ({ page, server, isMobile }) => {
  await page.goto(lowTide)
  // Low Tide 2 is 3:20 long, so it can be analysed.
  const analyse = await openMenu(page, rowMenu(page, 2, isMobile), 'Analyse again')
  await analyse.click()
  await expect(page.getByRole('status').filter({ hasText: 'Analysing this track.' })).toBeVisible()
  expect(server.analysed).toEqual([albums[0].tracks[1].id])

  // Low Tide 1 is 4 s long: the server analyses tracks from 1 to 15 minutes.
  await page.keyboard.press('Escape')
  await openMenu(page, rowMenu(page, 1, isMobile), 'Track details')
  await expect(page.getByRole('menuitem', { name: 'Analyse again' })).toHaveCount(0)
  await page.keyboard.press('Escape')

  const album = await openMenu(page, albumMenu(page), 'Analyse again')
  await album.click()
  await expect(page.getByRole('status').filter({ hasText: 'Analysing 1 track.' })).toBeVisible()
  expect(server.analysed).toEqual([albums[0].tracks[1].id, albums[0].id])
})

test('only admins see Analyse again', async ({ page, server, isMobile }) => {
  server.role = 'User'
  await page.goto(lowTide)
  await openMenu(page, rowMenu(page, 2, isMobile), 'Track details')
  await expect(page.getByRole('menuitem', { name: 'Analyse again' })).toHaveCount(0)
  await page.keyboard.press('Escape')
  await openMenu(page, albumMenu(page), 'Play next')
  await expect(page.getByRole('menuitem', { name: 'Analyse again' })).toHaveCount(0)
})

test('Analyse again is hidden offline', async ({ page, isMobile }) => {
  await page.goto(lowTide)
  await expect(row(page, 2)).toBeVisible()
  // The app's own module, so it shares the page's Jotai store.
  await page.evaluate(() => import('/src/state/net.ts').then((m: { setOffline: (off: boolean) => void }) => m.setOffline(true)))
  await openMenu(page, rowMenu(page, 2, isMobile), 'Track details')
  await expect(page.getByRole('menuitem', { name: 'Analyse again' })).toHaveCount(0)
  await page.keyboard.press('Escape')
  await openMenu(page, albumMenu(page), 'Play next')
  await expect(page.getByRole('menuitem', { name: 'Analyse again' })).toHaveCount(0)
})
