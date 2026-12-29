import type { Page } from '@playwright/test'
import { expect, real, test } from './mock-api.ts'

// Task 494: the sidebar's and Up next's edges can be dragged. The rules are in src/lib/barWidths.ts.
test.skip(real, 'needs the mocked library')

const left = (page: Page) => page.getByRole('separator', { name: 'Width of the sidebar' })
const right = (page: Page) => page.getByRole('separator', { name: 'Width of Up next' })

/** The widths that show: sidebar (wide or narrow), content and Up next (0 when closed). */
const widths = (page: Page) => page.evaluate(() => {
  const width = (selector: string) => document.querySelector<HTMLElement>(selector)?.offsetWidth ?? 0
  return [width('.sidebar') || width('.rail'), width('.content'), width('.np')]
})

async function drag(page: Page, edge: ReturnType<typeof left>, by: number) {
  const box = (await edge.boundingBox())!
  const x = box.x + box.width / 2
  await page.mouse.move(x, 300)
  await page.mouse.down()
  await page.mouse.move(x + by, 300, { steps: 5 })
  await page.mouse.up()
}

const saved = (page: Page) => page.evaluate(() => [localStorage.getItem('coral.sideWidth'), localStorage.getItem('coral.panelWidth')])

async function openUpNext(page: Page) {
  await page.goto('/albums')
  await page.locator('.cards .card').first().click()
  await page.locator('.hero').getByRole('button', { name: 'Play', exact: true }).click()
  await page.getByRole('region', { name: 'Player' }).filter({ visible: true }).getByRole('button', { name: /^Up next/ }).click()
  await expect(page.locator('.np')).toBeVisible()
}

test('a phone has no edges, whatever is saved', async ({ page, isMobile }) => {
  test.skip(!isMobile, 'phone only')
  await page.addInitScript(() => localStorage.setItem('coral.sideWidth', '76'))
  await page.goto('/albums')
  await expect(page.locator('.cards .card').first()).toBeVisible()
  await expect(left(page)).toBeHidden()
  await expect(page.locator('.rail')).toBeHidden()
  await expect(page.locator('.tabbar')).toBeVisible()
})

test.describe('on a desktop', () => {
  test.skip(({ isMobile }) => isMobile, 'desktop only')

  test('the sidebar is dragged within its limits, snaps, and a double-click puts it back', { tag: '@firefox' }, async ({ page }) => {
    await page.goto('/albums')
    await drag(page, left(page), 60)
    expect(await widths(page)).toEqual([300, 980, 0])
    await drag(page, left(page), 500)
    expect(await widths(page)).toEqual([420, 860, 0])
    await drag(page, left(page), -240)
    expect(await widths(page)).toEqual([200, 1080, 0])
    await drag(page, left(page), -100)
    await expect(page.locator('.rail')).toBeVisible()
    await expect(page.locator('.sidebar')).toBeHidden()
    expect(await widths(page)).toEqual([76, 1204, 0])
    await drag(page, left(page), 160)
    await expect(page.locator('.sidebar')).toBeVisible()
    expect(await widths(page)).toEqual([236, 1044, 0])
    await left(page).dblclick()
    await expect.poll(() => widths(page)).toEqual([240, 1040, 0])
  })

  test('Up next is dragged within its limits, and a double-click puts it back', { tag: '@firefox' }, async ({ page }) => {
    await openUpNext(page)
    await drag(page, right(page), -40)
    expect(await widths(page)).toEqual([240, 640, 400])
    await drag(page, right(page), 400)
    expect(await widths(page)).toEqual([240, 740, 300])
    await right(page).dblclick()
    await expect.poll(() => widths(page)).toEqual([240, 680, 360])
  })

  test('both widths stay after a reload, and a click on an edge changes nothing', async ({ page }) => {
    await openUpNext(page)
    await drag(page, left(page), 40)
    await drag(page, right(page), 30)
    await left(page).click()
    expect(await saved(page)).toEqual(['280', '330'])
    await page.reload()
    await expect(page.locator('.sidebar')).toBeVisible()
    expect((await widths(page))[0]).toBe(280)
    await expect(left(page)).toHaveAttribute('aria-valuenow', '280')
  })

  test('the arrow keys move a focused edge', { tag: '@firefox' }, async ({ page }) => {
    await openUpNext(page)
    await left(page).focus()
    await page.keyboard.press('ArrowRight')
    await expect.poll(() => widths(page)).toEqual([256, 664, 360])
    for (let i = 0; i < 4; i++) await page.keyboard.press('ArrowLeft')
    await expect.poll(() => widths(page)).toEqual([200, 720, 360])
    await page.keyboard.press('ArrowLeft')
    await expect(page.locator('.rail')).toBeVisible()
    await page.keyboard.press('ArrowRight')
    await expect.poll(() => widths(page)).toEqual([200, 720, 360])
    await right(page).focus()
    await page.keyboard.press('ArrowLeft')
    await expect.poll(() => widths(page)).toEqual([200, 704, 376])
  })

  test('arrow keys with a modifier stay the browser’s', async ({ page }) => {
    await page.goto('/albums')
    await left(page).focus()
    await page.evaluate(() => {
      const taken: string[] = []
      Object.assign(window, { taken })
      // On window, after React's own handlers.
      window.addEventListener('keydown', (e) => { if (e.defaultPrevented) taken.push(`${e.altKey} ${e.key}`) })
    })
    const taken = () => page.evaluate(() => (window as unknown as { taken: string[] }).taken)
    // Right first: a browser that goes Back on Alt+Left has no page to go forward to.
    for (const modifier of ['Shift', 'Control', 'Meta', 'Alt']) await left(page).press(`${modifier}+ArrowRight`)
    for (const modifier of ['Shift', 'Control', 'Meta']) await left(page).press(`${modifier}+ArrowLeft`)
    expect(await taken()).toEqual([])
    expect(await saved(page)).toEqual([null, null])
    expect((await widths(page))[0]).toBe(240)
    await left(page).press('ArrowRight')
    expect(await taken()).toEqual(['false ArrowRight'])
    await expect.poll(async () => (await widths(page))[0]).toBe(256)
  })

  for (const [side, panel, shown] of [['5000', '"x"', 420], ['"x"', '-3', 240], ['{', 'null', 240]] as const) {
    test(`a broken saved width (${side}, ${panel}) keeps the layout`, async ({ page }) => {
      await page.addInitScript(([s, p]) => {
        localStorage.setItem('coral.sideWidth', s)
        localStorage.setItem('coral.panelWidth', p)
      }, [side, panel])
      await openUpNext(page)
      const [sidebar, content, upNext] = await widths(page)
      expect(sidebar).toBe(shown)
      expect(content).toBeGreaterThanOrEqual(420)
      expect(upNext).toBeGreaterThanOrEqual(300)
    })
  }

  test('the content keeps 420, and the chosen widths come back in a larger window', async ({ page }) => {
    await page.addInitScript(() => {
      localStorage.setItem('coral.sideWidth', '420')
      localStorage.setItem('coral.panelWidth', '560')
    })
    await page.setViewportSize({ width: 1500, height: 800 })
    await openUpNext(page)
    expect(await widths(page)).toEqual([420, 520, 560])
    const at = async (width: number) => {
      await page.setViewportSize({ width, height: 800 })
      return widths(page)
    }
    expect(await at(1280)).toEqual([420, 420, 440])
    expect(await at(1100)).toEqual([380, 420, 300])
    // No room: a drag outwards stops at once, and the chosen widths stay saved.
    await drag(page, left(page), 100)
    await drag(page, right(page), -100)
    expect(await widths(page)).toEqual([380, 420, 300])
    expect(await saved(page)).toEqual(['420', '560'])
    expect(await at(1099)).toEqual([319, 420, 360])
    await expect(right(page)).toBeHidden()
    expect(await at(1024)).toEqual([244, 420, 360])
    await page.setViewportSize({ width: 1000, height: 800 })
    await expect(page.locator('.rail')).toBeVisible()
    await expect(left(page)).toBeHidden()
    expect((await widths(page))[0]).toBe(76)
    expect(await at(1500)).toEqual([420, 520, 560])
  })

  test('a page a fraction wide (browser zoom) keeps the chosen widths where there is no room', async ({ page }) => {
    await page.addInitScript(() => {
      localStorage.setItem('coral.sideWidth', '420')
      localStorage.setItem('coral.panelWidth', '560')
    })
    await page.setViewportSize({ width: 1101, height: 800 })
    await openUpNext(page)
    for (const [cut, viewport] of [['0.1px', 1101], ['0.6px', 1101], ['0.4px', 1281]] as const) {
      await page.setViewportSize({ width: viewport, height: 800 })
      await page.addStyleTag({ content: `.app { right: ${cut} !important }` })
      for (const by of [100, 1]) {
        await drag(page, left(page), by)
        await drag(page, right(page), -by)
      }
      await left(page).press('ArrowRight')
      await right(page).press('ArrowLeft')
      expect(await saved(page)).toEqual(['420', '560'])
    }
  })

  test('Up next holds its width while the sidebar is dragged, and only the sidebar is saved', { tag: '@firefox' }, async ({ page }) => {
    await page.addInitScript(() => {
      localStorage.setItem('coral.sideWidth', '420')
      localStorage.setItem('coral.panelWidth', '560')
    })
    await openUpNext(page)
    expect(await widths(page)).toEqual([420, 420, 440])
    const box = (await left(page).boundingBox())!
    await page.mouse.move(box.x + 4, 300)
    await page.mouse.down()
    await page.mouse.move(box.x - 96, 300, { steps: 5 })
    await expect.poll(() => widths(page)).toEqual([320, 520, 440])
    await page.mouse.up()
    await expect.poll(() => widths(page)).toEqual([320, 420, 540])
    expect(await saved(page)).toEqual(['320', '560'])
  })

  test('the narrow sidebar comes out also when Up next is wide', async ({ page }) => {
    await page.addInitScript(() => {
      localStorage.setItem('coral.sideWidth', '76')
      localStorage.setItem('coral.panelWidth', '560')
    })
    await page.setViewportSize({ width: 1100, height: 800 })
    await openUpNext(page)
    expect(await widths(page)).toEqual([76, 464, 560])
    await drag(page, left(page), 200)
    expect(await widths(page)).toEqual([200, 420, 480])
  })

  test('the narrow sidebar has the wide one’s items in its order, and a search field on Search', async ({ page }) => {
    const items = (bar: string) => page.locator(bar).getByRole('link').evaluateAll((all) => all.map((a) => a.getAttribute('aria-label') ?? a.textContent))
    await page.goto('/playlists')
    await expect(page.locator('.sidebar').getByRole('link', { name: 'Night Drive' })).toBeVisible()
    const [, ...wide] = await items('.sidebar') // the first is the logo
    await page.evaluate(() => localStorage.setItem('coral.sideWidth', '76'))
    await page.reload()
    const rail = page.locator('.rail')
    await expect(rail.getByRole('link', { name: 'Night Drive' })).toBeVisible()
    expect(await items('.rail')).toEqual(['Search', ...wide])
    await rail.getByRole('link', { name: 'Night Drive' }).click()
    await expect(rail.locator('[aria-current=page]')).toHaveText('Night Drive')
    await rail.getByRole('link', { name: 'Search' }).click()
    await expect(page.getByRole('searchbox', { name: 'Search' })).toHaveCount(1)
    await expect(page.getByRole('searchbox', { name: 'Search' })).toBeFocused()
    await rail.getByRole('link', { name: 'Settings' }).click()
    await expect(page).toHaveURL(/\/settings$/)
  })

  test('in a low window the narrow sidebar scrolls to its last playlist', { tag: '@firefox' }, async ({ page }) => {
    await page.route((u) => u.pathname === '/api/playlists', (r) => r.fulfill({ json: Array.from({ length: 30 }, (_, i) => ({
      id: `00000000-0000-4000-8000-0000000ff0${10 + i}`, name: `List ${i + 1}`, description: '', trackCount: 0, durationInSeconds: 0, artworks: [],
      createdAt: '2026-12-10T12:00:00Z', updatedAt: '2026-12-10T12:00:00Z',
    })) }))
    await page.setViewportSize({ width: 950, height: 400 })
    await page.goto('/albums')
    const last = page.locator('.rail').getByRole('link', { name: 'List 30' })
    await expect(last).toBeAttached()
    await page.locator('.rail').getByRole('link', { name: 'Home' }).hover()
    await expect(async () => {
      await page.mouse.wheel(0, 2000)
      await expect(last).toBeInViewport({ timeout: 200 })
    }).toPass()
    await expect(page.locator('.rail').getByRole('link', { name: 'Settings' })).toBeInViewport()
  })

  test('a drag saves once, at its end, and React changes nothing on the way', { tag: '@firefox' }, async ({ page }) => {
    await page.goto('/albums')
    await expect(page.locator('.cards .card').first()).toBeVisible()
    await page.evaluate(() => {
      const seen = { saves: 0, changes: 0 }
      Object.assign(window, { seen })
      const save = localStorage.setItem.bind(localStorage)
      Storage.prototype.setItem = (key: string, value: string) => {
        if (key === 'coral.sideWidth') seen.saves++
        save(key, value)
      }
      // The page itself; the edge writes to .app and <body> only.
      new MutationObserver((list) => { seen.changes += list.length })
        .observe(document.querySelector('.content')!, { subtree: true, childList: true, attributes: true, characterData: true })
    })
    const seen = () => page.evaluate(() => (window as unknown as { seen: { saves: number; changes: number } }).seen)
    const box = (await left(page).boundingBox())!
    await page.mouse.move(box.x + 4, 300)
    await page.mouse.down()
    await page.mouse.move(box.x + 104, 300, { steps: 20 })
    await expect.poll(async () => (await widths(page))[0]).toBe(340)
    expect(await seen()).toEqual({ saves: 0, changes: 0 })
    await page.mouse.up()
    await expect.poll(async () => (await seen()).saves).toBe(1)
    await expect(page.locator('body')).not.toHaveClass(/resizing/)
  })

  test('Up next closed during a drag leaves no drag behind', { tag: '@firefox' }, async ({ page }) => {
    await openUpNext(page)
    const box = (await right(page).boundingBox())!
    await page.mouse.move(box.x + 4, 300)
    await page.mouse.down()
    await page.mouse.move(box.x - 20, 300)
    await page.keyboard.press('Escape')
    await expect(page.locator('.np')).toHaveCount(0)
    await page.mouse.up()
    await expect(page.locator('body')).not.toHaveClass(/resizing/)
  })
})
