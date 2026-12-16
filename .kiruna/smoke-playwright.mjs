// Smoke test for Playwright in the agent image (agent-image.yml runs it as uid 1000 on amd64 and arm64):
// the headless shell starts, plays audio with no click (--autoplay-policy=no-user-gesture-required, as the tests and
// playwright-cli use) and decodes what Coral streams (AAC and FLAC in MP4). Usage: node smoke-playwright.mjs
// PLAYWRIGHT_DIR is the folder with Playwright's node_modules (default /opt/playwright, the image's).
import { createRequire } from 'node:module'
import { join } from 'node:path'

const dir = process.env.PLAYWRIGHT_DIR ?? '/opt/playwright'
const { chromium } = createRequire(join(dir, 'package.json'))('playwright')

/** A 2 s, 440 Hz mono WAV as a data URI. */
function wav() {
  const rate = 8000, n = rate * 2, data = Buffer.alloc(44 + n * 2)
  data.write('RIFF', 0); data.writeUInt32LE(36 + n * 2, 4); data.write('WAVEfmt ', 8)
  data.writeUInt32LE(16, 16); data.writeUInt16LE(1, 20); data.writeUInt16LE(1, 22)
  data.writeUInt32LE(rate, 24); data.writeUInt32LE(rate * 2, 28); data.writeUInt16LE(2, 32); data.writeUInt16LE(16, 34)
  data.write('data', 36); data.writeUInt32LE(n * 2, 40)
  for (let i = 0; i < n; i++) data.writeInt16LE(Math.round(Math.sin((2 * Math.PI * 440 * i) / rate) * 8000), 44 + i * 2)
  return `data:audio/wav;base64,${data.toString('base64')}`
}

const browser = await chromium.launch({ args: ['--autoplay-policy=no-user-gesture-required'] })
let failed = false
try {
  const page = await browser.newPage()
  console.info('browser', browser.version())
  const codecs = await page.evaluate(() => Object.fromEntries(
    ['audio/mp4; codecs="mp4a.40.2"', 'audio/mp4; codecs="flac"'].map((t) => [t, MediaSource.isTypeSupported(t)])))
  for (const [type, ok] of Object.entries(codecs)) {
    console.info(`${ok ? 'ok  ' : 'FAIL'} MediaSource ${type}`)
    if (!ok) failed = true
  }
  await page.setContent(`<audio id="a" src="${wav()}"></audio>`)
  // No click: the page itself starts the audio.
  await page.evaluate(() => document.getElementById('a').play())
  await page.waitForFunction(() => document.getElementById('a').currentTime > 0, null, { timeout: 10_000 })
  console.info('ok   audio plays without a click')
} catch (e) {
  console.error('FAIL', e)
  failed = true
} finally {
  await browser.close()
}
process.exit(failed ? 1 : 0)
