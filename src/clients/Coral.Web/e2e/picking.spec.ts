import type { Page } from '@playwright/test'
import { albums, expect, real, test } from './mock-api.ts'

// Picking rows (mouse layouts only): Ctrl/⌘-click and Shift-click pick without playing, a right-click on a picked
// row opens the pick's menu, Esc clears.

test.beforeEach(() => {
  test.skip(real, 'the fake library has Low Tide')
  test.skip(test.info().project.name === 'phone', 'picking is for mouse layouts')
})

const lowTide = albums[0]
const row = (page: Page, n: number) => page.getByRole('listitem', { name: `Low Tide ${n}`, exact: true })
const mod = process.platform === 'darwin' ? 'Meta' : 'Control'

test('Ctrl and Shift pick rows, and a right-click opens their menu', async ({ page }) => {
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 1).click({ modifiers: [mod] })
  await row(page, 3).click({ modifiers: ['Shift'] })

  await expect(page.locator('.tr.selected')).toHaveCount(3)
  await expect(page.locator('.tr.playing')).toHaveCount(0)

  await row(page, 2).click({ button: 'right' })
  const menu = page.getByRole('menu')
  await expect(menu).toContainText('3 tracks')
  await expect(menu.getByRole('menuitem', { name: 'Play next' })).toBeVisible()
  await expect(menu.getByRole('menuitem', { name: 'Edit tags' })).toBeVisible()

  await page.keyboard.press('Escape')
  await page.keyboard.press('Escape')
  await expect(page.locator('.tr.selected')).toHaveCount(0)
})

test('a plain click clears the pick and plays, and a right-click outside it opens that row', async ({ page }) => {
  await page.goto(`/albums/${lowTide.id}`)
  await row(page, 1).click({ modifiers: [mod] })
  await row(page, 2).click({ modifiers: [mod] })
  await expect(page.locator('.tr.selected')).toHaveCount(2)

  await row(page, 3).click({ button: 'right' })
  await expect(page.getByRole('menu')).not.toContainText('tracks')
  await expect(page.locator('.tr.selected')).toHaveCount(0)

  await page.keyboard.press('Escape')
  await row(page, 1).click({ modifiers: [mod] })
  await row(page, 2).click({ modifiers: [mod] })
  await expect(page.locator('.tr.playing')).toHaveCount(0)
  await row(page, 3).click()
  await expect(page.locator('.tr.selected')).toHaveCount(0)
  await expect(page.locator('.tr.playing')).toHaveAccessibleName('Low Tide 3')
})
