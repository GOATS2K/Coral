import { albums, expect, real, test } from './mock-api.ts'

// With nothing after the playing track, Up next says that the queue is empty and which track More like this goes on from.
test.skip(real, 'needs the mocked album')

test('an empty Up next names the last track in the queue while autoplay is on', async ({ page, isMobile, errors }) => {
  // One long word: it wraps, and the page doesn't get wider.
  const title = 'Lowtide'.repeat(20)
  const tracks = albums[0].tracks.map((t, i, all) => (i === all.length - 1 ? { ...t, title, durationInSeconds: 200 } : t))
  await page.route((u) => u.pathname === `/api/albums/${albums[0].id}`, (r) => r.fulfill({ json: { ...albums[0], tracks } }))
  await page.goto(`/albums/${albums[0].id}`)
  await page.getByRole('listitem', { name: title }).press('Enter')
  const player = page.getByRole('region', { name: 'Player' }).filter({ visible: true })
  await expect(player.getByRole('button', { name: 'Pause' })).toBeVisible()
  // The 4 s stream would end during the test
  await player.getByRole('button', { name: 'Pause' }).click()

  const named = `The queue is empty, playing more like ${title}.`
  if (isMobile) await player.getByRole('link', { name: new RegExp(title) }).click()
  else await player.getByRole('button', { name: 'Up next' }).click()
  const list = page.locator(isMobile ? '.npp' : '.np')
  const line = list.locator('.empty-line').filter({ hasText: 'The queue is empty' })
  await expect(line).toHaveText(named)
  expect(await line.evaluate((e) => e.scrollWidth <= e.clientWidth)).toBe(true)

  // Repeat all starts the queue again, so More like this doesn't play.
  const repeat = page.getByRole('button', { name: /^Repeat/ }).filter({ visible: true })
  await repeat.click()
  await expect(line).toHaveText('The queue is empty.')
  await repeat.click()
  await repeat.click()
  await expect(line).toHaveText(named)
  await list.getByRole('button', { name: 'Autoplay' }).click()
  await expect(line).toHaveText('The queue is empty.')
  await list.getByRole('button', { name: 'Autoplay' }).click()
  await expect(line).toHaveText(named)

  if (!isMobile) {
    await list.getByRole('link', { name: 'See all' }).click()
    await expect(page.locator('.page .empty-line')).toHaveText(named)
  }
  expect(errors).toEqual([])
})
