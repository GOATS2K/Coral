/// <reference lib="dom" />
import type { Page } from '@playwright/test'
import { expect, real, test, type MockServer } from './mock-api.ts'

// The sign-in page when the server lets this device in without a password: the card in the fields' place, both ways
// to sign in, a refusal, and that nothing signs in until the user presses Sign in.

test.beforeEach(() => test.skip(real, 'mocked server answers'))

const signOut = (page: Page) => page.locator('.card-button', { hasText: 'Sign out' })
const username = (page: Page) => page.getByRole('textbox', { name: 'Username' })
const password = (page: Page) => page.getByRole('textbox', { name: 'Password' })
const signIn = (page: Page) => page.getByRole('button', { name: 'Sign in', exact: true })
const card = (page: Page) => page.getByRole('status').filter({ hasText: 'Sign in available' })
const usePassword = (page: Page) => page.getByRole('button', { name: 'Use a username and password' })
const noPassword = (page: Page) => page.getByRole('button', { name: 'Sign in without a password' })
const status = /^\/api\/Auth\/status$/

/** Signed in and on Settings, on a server that lets this device in without a password. */
async function openSettings(page: Page, server: MockServer) {
  server.local = true
  await page.goto('/settings')
  await expect(signOut(page)).toBeVisible()
}

/** Signed in, then Sign out. */
async function signedOut(page: Page, server: MockServer) {
  await openSettings(page, server)
  await signOut(page).click()
}

test('after Sign out the card shows, and Sign in works without a password', { tag: '@firefox' }, async ({ page, server }) => {
  await signedOut(page, server)
  await expect(card(page)).toHaveText('Sign in available No password needed on this network.')
  await expect(username(page)).toBeHidden()
  await expect(signIn(page)).toBeEnabled()
  await expect(signIn(page)).toBeFocused()
  await page.reload()
  await expect(card(page)).toBeVisible()
  expect(server.localCalls).toBe(0)
  await signIn(page).click()
  await expect(signOut(page)).toBeVisible()
  expect(server.localCalls).toBe(1)
})

test('the fields and the card take turns', { tag: '@firefox' }, async ({ page, server }) => {
  await signedOut(page, server)
  await usePassword(page).click()
  await expect(username(page)).toBeFocused()
  await expect(card(page)).toBeHidden()
  await expect(signIn(page)).toBeDisabled()
  await noPassword(page).click()
  await expect(card(page)).toBeVisible()
  await usePassword(page).click()
  await username(page).fill('jp')
  await password(page).fill('password')
  await signIn(page).click()
  await expect(signOut(page)).toBeVisible()
  expect(server.localCalls).toBe(0)
})

test('refused after all: the fields come back with the ring', async ({ page, server }) => {
  server.localRefusal = 403
  await signedOut(page, server)
  await signIn(page).click()
  await expect(page.getByRole('alert')).toHaveText('Enter your username and password')
  await expect(password(page)).toHaveAttribute('aria-invalid', 'true')
  await expect(username(page)).toBeFocused()
  await expect(noPassword(page)).toBeHidden()
  await expect(usePassword(page)).toBeHidden()
  await expect(signIn(page)).toBeDisabled()
})

test('a first visit the server refuses shows the fields', async ({ page, server }) => {
  server.local = true
  server.localRefusal = 403
  await page.route((u) => u.pathname === '/api/Auth/status', (r) => r.fulfill({
    json: { requiresSetup: false, isAuthenticated: false, localSignInAvailable: true, instanceId: 'e2e' },
  }))
  await page.goto('/')
  await expect(username(page)).toBeVisible()
  await expect(card(page)).toBeHidden()
  expect(server.localCalls).toBeGreaterThan(0)
})

test('a slow status shows the fields, then the card', async ({ page, server }) => {
  await openSettings(page, server)
  const held = server.hold(status)
  await signOut(page).click()
  await expect(username(page)).toBeFocused()
  await expect(signIn(page)).toBeDisabled()
  await expect.poll(held.requests).toBeGreaterThan(0)
  held.release()
  await expect(card(page)).toBeVisible()
})

test('someone typing when the answer comes keeps the fields', { tag: '@firefox' }, async ({ page, server }) => {
  await openSettings(page, server)
  const held = server.hold(status)
  await signOut(page).click()
  await username(page).pressSequentially('jp')
  held.release()
  await expect(noPassword(page)).toBeVisible()
  await expect(username(page)).toHaveValue('jp')
  await expect(username(page)).toBeFocused()
})

// How browsers and password managers fill a field: the value, then an input event with no inputType (some after a
// key event), or with insertReplacementText.
for (const [name, inputType] of [['a plain event', null], ['an input event with no type', ''], ['a replacement', 'insertReplacementText']] as const) {
  test(`a username and password filled in by the browser give way to the card (${name})`, { tag: '@firefox' }, async ({ page, server }) => {
    await openSettings(page, server)
    const held = server.hold(status)
    await signOut(page).click()
    for (const [field, value] of [[username(page), 'jp'], [password(page), 'password']] as const) {
      await field.evaluate((el, [text, type]) => {
        el.focus()
        el.dispatchEvent(new KeyboardEvent('keydown', { bubbles: true, key: 'Unidentified' }))
        Object.getOwnPropertyDescriptor(HTMLInputElement.prototype, 'value')?.set?.call(el, text)
        el.dispatchEvent(type === null ? new Event('input', { bubbles: true }) : new InputEvent('input', { bubbles: true, inputType: type }))
        el.dispatchEvent(new Event('change', { bubbles: true }))
      }, [value, inputType] as const)
      await expect(field).toHaveValue(value)
    }
    held.release()
    await expect(card(page)).toBeVisible()
    await signIn(page).click()
    await expect(signOut(page)).toBeVisible()
    expect(server.localCalls).toBe(1)
  })
}

test('Enter held down on Sign out signs nothing in', { tag: '@firefox' }, async ({ page, server }) => {
  await openSettings(page, server)
  await signOut(page).focus()
  await page.keyboard.down('Enter')
  await expect(signIn(page)).toBeFocused()
  // Each further down of a held key is a repeat.
  for (let i = 0; i < 5; i++) await page.keyboard.down('Enter')
  await page.keyboard.up('Enter')
  await expect(card(page)).toBeVisible()
  expect(server.localCalls).toBe(0)
  await page.keyboard.press('Enter')
  await expect(signOut(page)).toBeVisible()
  expect(server.localCalls).toBe(1)
})

test('not allowed: the page has the fields only', async ({ page }) => {
  await page.goto('/settings')
  await expect(signOut(page)).toBeVisible()
  const answered = page.waitForResponse((r) => status.test(new URL(r.url()).pathname))
  await signOut(page).click()
  await answered
  await expect(username(page)).toBeVisible()
  await expect(card(page)).toBeHidden()
  await expect(noPassword(page)).toBeHidden()
})

test('a server reset since then opens setup', async ({ page, server }) => {
  server.localRefusal = 409
  await signedOut(page, server)
  await expect(card(page)).toBeVisible()
  server.setup = true
  await signIn(page).click()
  await expect(page.getByRole('heading', { name: 'Create the admin account' })).toBeVisible()
})

test('a server that stopped: Can’t reach Coral, then the card again', async ({ page, server }) => {
  await signedOut(page, server)
  await expect(card(page)).toBeVisible()
  server.localRefusal = 503
  await signIn(page).click()
  await expect(page.getByRole('alert')).toContainText('Can’t reach Coral')
  await page.getByRole('button', { name: 'Try again' }).click()
  await expect(card(page)).toBeVisible()
  await expect(signIn(page)).toBeEnabled()
})
