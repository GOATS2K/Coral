import type { Page } from '@playwright/test'
import { expect, gpuStatus, pickFolders, real, test } from './mock-api.ts'

// The NVIDIA GPU files: the offer after a big music folder is added, and Settings › Sound analysis › GPU.

test.beforeEach(() => test.skip(real, 'needs a server with an NVIDIA GPU'))

const card = (page: Page) => page.locator('.set-card.gpu')
const dialog = (page: Page) => page.getByRole('dialog')

async function addFolder(page: Page) {
  await (await pickFolders(page, '/music/big')).getByRole('button', { name: 'Done' }).click()
}

test('Settings hides the GPU group without an NVIDIA GPU', async ({ page }) => {
  await page.goto('/settings/sound-analysis')
  await expect(page.getByText('Tracks at once')).toBeVisible()
  await expect(page.getByRole('heading', { name: 'GPU' })).toHaveCount(0)
})

test('Settings downloads the files after showing each one, and cancels', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  await page.goto('/settings/sound-analysis')
  await expect(card(page)).toContainText('NVIDIA GeForce RTX 3080')
  await expect(card(page)).toContainText('Download 2 GB of files to use it.')

  await page.getByRole('button', { name: 'Download' }).click()
  await expect(dialog(page).getByRole('heading', { name: 'Files to download' })).toBeVisible()
  const rows = dialog(page).locator('.dlg-files li')
  await expect(rows).toHaveCount(5)
  await expect(rows.nth(0)).toContainText('ONNX Runtime GPU')
  await expect(rows.nth(0)).toContainText('Microsoft · nuget.org')
  await expect(rows.nth(4)).toContainText('cuDNN')
  await expect(rows.nth(4)).toContainText('NVIDIA · developer.download.nvidia.com')

  await dialog(page).getByRole('button', { name: 'Download' }).click()
  await expect(dialog(page)).toHaveCount(0)
  await expect(card(page)).toContainText('Downloading: cuBLAS')
  await expect(card(page)).toContainText('41% · 352 MB of 839 MB · File 3 of 5')
  expect(server.gpuCalls).toEqual(['download'])

  await card(page).getByRole('button', { name: 'Cancel' }).click()
  await expect(card(page)).toContainText('Download 2 GB of files to use it.')
  expect(server.gpuCalls).toEqual(['download', 'cancel'])
})

const lines: [Parameters<typeof gpuStatus>, string][] = [
  [['DriverTooOld'], 'Update the NVIDIA driver to version 580 or newer.'],
  [['RestartNeeded'], 'Restart Coral to use it.'],
  [['InUse'], 'Analysis runs on this GPU.'],
  [['NotUsed'], 'Coral can’t use this GPU. Analysis runs on the CPU.'],
  [['Failed', { reason: 'Space' }], 'The server is out of space.'],
  [['Failed', { reason: 'Checksum' }], 'The files were damaged. Try again.'],
  [['RemoveRestart'], 'Restart Coral to remove the files.'],
]
for (const [status, line] of lines) {
  test(`Settings shows ${status[0]}${status[1]?.reason ? ` (${status[1].reason})` : ''}`, async ({ page, server }) => {
    server.gpu = gpuStatus(...status)
    await page.goto('/settings/sound-analysis')
    await expect(card(page)).toContainText(line)
  })
}

test('a Mac’s own GPU shows its state with no files to download or remove', async ({ page, server }) => {
  server.gpu = gpuStatus('InUse', { gpu: 'Apple M1 Pro', builtIn: true, downloadBytes: 0, files: [] })
  await page.goto('/settings/sound-analysis')
  await expect(card(page)).toContainText('Apple M1 Pro')
  await expect(card(page)).toContainText('Analysis runs on this GPU.')
  await expect(card(page).getByRole('button')).toHaveCount(0)
  await expect(page.getByText('The files come from NVIDIA and Microsoft.', { exact: false })).toHaveCount(0)
  if (process.env.CORAL_SHOTS) await page.screenshot({ path: `${process.env.CORAL_SHOTS}/web-built-in-${test.info().project.name}.png`, fullPage: true })

  server.gpu = gpuStatus('NotUsed', { gpu: 'Apple M1 Pro', builtIn: true, downloadBytes: 0, files: [] })
  await page.reload()
  await expect(card(page)).toContainText('Coral can’t use this GPU. Analysis runs on the CPU.')
  await expect(card(page).getByRole('button')).toHaveCount(0)
})

test('Settings removes the files after asking', async ({ page, server }) => {
  server.gpu = gpuStatus('InUse')
  await page.goto('/settings/sound-analysis')
  await card(page).getByRole('button', { name: 'Remove' }).click()
  await expect(dialog(page)).toContainText('Analysis runs on the CPU after Coral restarts.')
  await dialog(page).getByRole('button', { name: 'Remove' }).click()
  await expect(card(page)).toContainText('Download 2 GB of files to use it.')
  expect(server.gpuCalls).toEqual(['remove'])
})

test('adding a big folder asks first; No scans on the CPU', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  await expect(dialog(page).getByRole('heading', { name: 'Use your GPU?' })).toBeVisible()
  await expect(dialog(page)).toContainText('Coral can scan your library faster with your GPU. This needs 2 GB of space. Coral must restart once.')
  await dialog(page).getByRole('button', { name: 'No' }).click()
  await expect(dialog(page)).toHaveCount(0)
  expect(server.gpuCalls).toEqual(['decline'])
})

test('Done’s answer is lost, and the folder waits for the GPU: the offer shows all the same', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  const wizard = await pickFolders(page, '/music/big')
  await page.route((u) => u.pathname === '/api/music-folders/batch', (r) => {
    server.folders = [{ id: '00000000-0000-4000-8000-0000000000f1', path: '/music/big', trackCount: 0, lastScan: '0001-01-01T00:00:00', albumsWithoutName: 'FolderName', scanHeld: true }]
    server.gpu = gpuStatus('Available', { heldScans: 1 })
    return r.fulfill({ status: 504 })
  })
  await wizard.getByRole('button', { name: 'Done' }).click()
  await expect(dialog(page).getByRole('heading', { name: 'Use your GPU?' })).toBeVisible()
})

test('Yes shows the files, downloads with progress, then restarts Coral', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await expect(dialog(page).locator('.dlg-files li')).toHaveCount(5)
  await dialog(page).getByRole('button', { name: 'Download' }).click()

  await expect(dialog(page)).toContainText('Downloading: cuBLAS')
  await expect(dialog(page)).toContainText('41% · 352 MB of 839 MB')
  await expect(dialog(page)).toContainText('File 3 of 5')

  server.gpu = gpuStatus('RestartNeeded', { heldScans: 1 })
  await expect(dialog(page).getByRole('heading', { name: 'Restart Coral' })).toBeVisible()
  await expect(dialog(page)).toContainText('The download is done. Restart Coral to start the scan.')
  await dialog(page).getByRole('button', { name: 'Restart' }).click()
  await expect(dialog(page)).toContainText('Coral is restarting. The scan starts after that.')

  // Back from the restart with the GPU build loaded.
  server.gpu = gpuStatus('InUse')
  await expect(dialog(page)).toHaveCount(0)
  expect(server.gpuCalls).toEqual(['download', 'restart'])
})

test('a failed download says the scan runs on the CPU', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await dialog(page).getByRole('button', { name: 'Download' }).click()
  await expect(dialog(page)).toContainText('Downloading: cuBLAS')

  server.gpu = gpuStatus('Failed', { reason: 'Download' })
  await expect(dialog(page).getByRole('heading', { name: 'Download failed' })).toBeVisible()
  await expect(dialog(page)).toContainText('Coral scans your library on the CPU.')
  await dialog(page).getByRole('button', { name: 'OK' }).click()
  await expect(dialog(page)).toHaveCount(0)
})

test('Cancel during the download scans on the CPU and doesn’t ask again', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await dialog(page).getByRole('button', { name: 'Download' }).click()
  await expect(dialog(page)).toContainText('Downloading: cuBLAS')
  await dialog(page).getByRole('button', { name: 'Cancel' }).click()
  await expect(dialog(page)).toHaveCount(0)
  expect(server.gpuCalls).toEqual(['download', 'cancel', 'decline'])
})

test('a page closed with the offer open asks again; the scan still waits', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  await expect(dialog(page).getByRole('heading', { name: 'Use your GPU?' })).toBeVisible()

  await page.goto('/albums')
  await expect(dialog(page).getByRole('heading', { name: 'Use your GPU?' })).toBeVisible()
  await dialog(page).getByRole('button', { name: 'No' }).click()
  await expect(dialog(page)).toHaveCount(0)
  expect(server.gpuCalls).toEqual(['decline'])

  // After a reload the app reads the status again: nothing waits, so nothing asks.
  const reads = server.count(/^\/api\/gpu$/)
  await page.reload()
  await expect.poll(reads).toBeGreaterThan(0)
  await expect(dialog(page)).toHaveCount(0)
})

test('a page closed during the download shows its progress again', async ({ page, server }) => {
  server.gpu = gpuStatus('Downloading', { heldScans: 1, download: { item: 'cuDNN', index: 5, count: 5, doneBytes: 421_000_000, totalBytes: 842_109_024 } })
  await page.goto('/')
  await expect(dialog(page)).toContainText('Downloading: cuDNN')
  await expect(dialog(page)).toContainText('File 5 of 5')
})

test('Esc and a click outside never answer No or stop the download', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await addFolder(page)
  const heading = (name: string) => dialog(page).getByRole('heading', { name })
  const dismiss = async () => {
    await page.keyboard.press('Escape')
    await page.mouse.click(4, 4)
  }

  await expect(heading('Use your GPU?')).toBeVisible()
  await dismiss()
  await expect(heading('Use your GPU?')).toBeVisible()

  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await expect(heading('Files to download')).toBeVisible()
  await dismiss()
  await expect(heading('Files to download')).toBeVisible()

  await dialog(page).getByRole('button', { name: 'Download' }).click()
  await expect(dialog(page)).toContainText('Downloading: cuBLAS')
  await dismiss()
  await expect(dialog(page)).toContainText('Downloading: cuBLAS')
  expect(server.gpuCalls).toEqual(['download'])
})

test('a download that can’t start says so and lets the scan run on the CPU', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await page.route((u) => u.pathname === '/api/gpu/download', (r) => r.fulfill({ status: 500, json: { error: 'Something went wrong.' } }))
  await addFolder(page)
  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await dialog(page).getByRole('button', { name: 'Download' }).click()

  await expect(dialog(page).getByRole('heading', { name: 'Download failed' })).toBeVisible()
  await expect(dialog(page)).toContainText('Coral scans your library on the CPU.')
  expect(server.gpuCalls).toEqual(['decline'])
  expect(server.gpu.heldScans).toBe(0)
  await dialog(page).getByRole('button', { name: 'OK' }).click()
  await expect(dialog(page)).toHaveCount(0)
})

test('a download started elsewhere shows its progress when this start is refused', async ({ page, server }) => {
  server.gpu = gpuStatus('Available')
  server.gpuOffer = true
  await page.route((u) => u.pathname === '/api/gpu/download', (r) => {
    server.gpu = { ...server.gpu, state: 'Downloading', download: { item: 'cuRAND', index: 4, count: 5, doneBytes: 10_000_000, totalBytes: 86_175_028 } }
    return r.fulfill({ status: 409, json: { error: 'The GPU files are already downloading or installed.' } })
  })
  await addFolder(page)
  await dialog(page).getByRole('button', { name: 'Yes' }).click()
  await dialog(page).getByRole('button', { name: 'Download' }).click()

  await expect(dialog(page)).toContainText('Downloading: cuRAND')
  expect(server.gpuCalls).toEqual([])
})
