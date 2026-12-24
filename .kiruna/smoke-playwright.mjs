// Smoke test for Playwright in the agent image (agent-image.yml runs it as uid 1000 on amd64 and arm64):
// the headless shell and Firefox start, play audio with no click and at the right speed (Firefox on a silent PulseAudio
// device), and decode what Coral streams (AAC and FLAC in MP4). Usage: node smoke-playwright.mjs
// PLAYWRIGHT_DIR is the folder with Playwright's node_modules (default /opt/playwright, the image's).
import { spawn } from 'node:child_process'
import { existsSync, mkdtempSync } from 'node:fs'
import { createRequire } from 'node:module'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

const dir = process.env.PLAYWRIGHT_DIR ?? '/opt/playwright'
const { chromium, firefox } = createRequire(join(dir, 'package.json'))('playwright')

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

/** A silent sound device for Firefox, as Coral.Web's e2e/silent-sound.ts starts one. Returns how to stop it. */
async function silentSound() {
  const dir = mkdtempSync(join(tmpdir(), 'sound-'))
  const socket = join(dir, 'native')
  const pulse = spawn('pulseaudio', [
    '-n', '--daemonize=no', '--exit-idle-time=-1', '--use-pid-file=no', '--disable-shm=yes',
    '-L', 'module-null-sink', '-L', `module-native-protocol-unix socket=${socket} auth-anonymous=1`,
  ], { env: { ...process.env, HOME: dir, XDG_RUNTIME_DIR: dir }, stdio: 'ignore' })
  pulse.on('error', (e) => console.error('FAIL', e.message))
  for (let i = 0; i < 100 && !existsSync(socket); i++) await new Promise((r) => setTimeout(r, 50))
  process.env.PULSE_SERVER = `unix:${socket}`
  return () => pulse.kill()
}

let failed = false

async function smoke(name, type, options) {
  let browser
  try {
    browser = await type.launch(options)
    const page = await browser.newPage()
    console.info(name, browser.version())
    const codecs = await page.evaluate(() => Object.fromEntries(
      ['audio/mp4; codecs="mp4a.40.2"', 'audio/mp4; codecs="flac"'].map((t) => [t, MediaSource.isTypeSupported(t)])))
    for (const [mime, ok] of Object.entries(codecs)) {
      console.info(`${ok ? 'ok  ' : 'FAIL'} ${name}: MediaSource ${mime}`)
      if (!ok) failed = true
    }
    await page.setContent(`<audio id="a" src="${wav()}"></audio>`)
    // No click: the page itself starts the audio. With no sound device, Firefox runs to the end at once.
    const seconds = await page.evaluate(async () => {
      const a = document.getElementById('a')
      const ended = new Promise((done) => a.addEventListener('ended', done, { once: true }))
      const start = performance.now()
      await a.play()
      await Promise.race([ended, new Promise((_, fail) => setTimeout(() => fail(new Error('the audio never ends')), 10_000))])
      return (performance.now() - start) / 1000
    })
    const ok = seconds > 1.7
    console.info(`${ok ? 'ok  ' : 'FAIL'} ${name}: 2 s of audio plays without a click, in ${seconds.toFixed(2)} s`)
    if (!ok) failed = true
  } catch (e) {
    console.error('FAIL', name, e)
    failed = true
  } finally {
    await browser?.close()
  }
}

await smoke('chromium', chromium, { args: ['--autoplay-policy=no-user-gesture-required'] })
const stopSound = await silentSound()
await smoke('firefox', firefox, { firefoxUserPrefs: { 'media.autoplay.default': 0 } })
stopSound()
process.exit(failed ? 1 : 0)
