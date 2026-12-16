import { readFileSync } from 'node:fs'
import type { Page } from '@playwright/test'
import { expect, real, test } from './mock-api.ts'

// Settings › About: the app's and the server's version, short commit and date.

const version = readFileSync(new URL('../../../../VERSION', import.meta.url), 'utf8').trim()
const row = (page: Page, title: 'App' | 'Server') =>
  page.locator('.set-card.about .set-row').filter({ hasText: title }).locator('.value')

test.beforeEach(() => test.skip(real, 'mocked server versions'))

test('the server row shows its version, short commit and date', async ({ page }) => {
  await page.goto('/settings')
  await expect(row(page, 'Server')).toHaveText('0.2.0 · 39acfc7 · 15 Dec 2026')
})

test('a server built without git shows its version alone', async ({ page }) => {
  await page.route((u) => u.pathname === '/api/Version', (r) => r.fulfill({ json: { version: '0.2.0' } }))
  await page.goto('/settings')
  await expect(row(page, 'Server')).toHaveText('0.2.0')
})

test('an older server without the version answer', async ({ page }) => {
  await page.route((u) => u.pathname === '/api/Version', (r) => r.fulfill({ status: 404, json: { error: 'Not found' } }))
  await page.goto('/settings')
  await expect(row(page, 'Server')).toHaveText('Older version')
})

test('the app row shows the VERSION file, the commit and its date', async ({ page }) => {
  await page.goto('/settings')
  const esc = version.replace(/[.+-]/g, (c) => `\\${c}`)
  await expect(row(page, 'App')).toHaveText(new RegExp(`^${esc} · [0-9a-f]{7} · \\d{1,2} [A-Z][a-z]{2} \\d{4}$`))
})

test('an app built without git shows its version alone', async ({ page }) => {
  await page.route((u) => u.pathname === '/__coral/build', (r) => r.fulfill({ json: { version } }))
  await page.goto('/settings')
  await expect(row(page, 'App')).toHaveText(version)
})

test('the version text can be selected', async ({ page }) => {
  await page.goto('/settings')
  await expect(row(page, 'Server')).toHaveCSS('user-select', 'text')
})
