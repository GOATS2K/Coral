import { spawn, spawnSync } from 'node:child_process'
import { existsSync, mkdtempSync, rmSync } from 'node:fs'
import { tmpdir } from 'node:os'
import { join } from 'node:path'
import type { FullConfig } from '@playwright/test'

/**
 * Playwright's global setup: a silent sound device (a PulseAudio null sink) for Firefox in CI and in a kiruna box, which
 * have no sound device. Without one, Firefox runs a track straight to its end and an AudioContext never starts. Chromium
 * brings its own silent device. A developer's own computer keeps its own sound.
 */
export default async function silentSound(config: FullConfig) {
  if (process.platform !== 'linux' || !(process.env.CI || process.env.KIRUNA) || process.env.PULSE_SERVER) return
  if (!config.projects.some((p) => p.name === 'firefox')) return
  if (spawnSync('pulseaudio', ['--version']).error) {
    const missing = 'pulseaudio is not installed. Tests that play audio in Firefox need it (apt-get install pulseaudio).'
    if (process.env.CI) throw new Error(missing)
    console.warn(missing)
    return
  }

  const dir = mkdtempSync(join(tmpdir(), 'coral-sound-'))
  const socket = join(dir, 'native')
  const pulse = spawn('pulseaudio', [
    '-n', '--daemonize=no', '--exit-idle-time=-1', '--use-pid-file=no', '--disable-shm=yes',
    '-L', 'module-null-sink', '-L', `module-native-protocol-unix socket=${socket} auth-anonymous=1`,
  ], { env: { ...process.env, HOME: dir, XDG_RUNTIME_DIR: dir }, stdio: ['ignore', 'ignore', 'pipe'] })
  let log = ''
  pulse.stderr.on('data', (d: Buffer) => { log += d.toString() })
  const stop = async () => {
    if (pulse.exitCode === null && pulse.signalCode === null) {
      const gone = new Promise((done) => pulse.once('exit', done))
      pulse.kill()
      await gone
    }
    rmSync(dir, { recursive: true, force: true })
  }
  for (const end = Date.now() + 10_000; !existsSync(socket);) {
    if (pulse.exitCode !== null || Date.now() > end) {
      await stop()
      throw new Error(`pulseaudio did not start:\n${log}`)
    }
    await new Promise((r) => setTimeout(r, 50))
  }
  // The browsers get it from the test workers, which get this process's environment.
  process.env.PULSE_SERVER = `unix:${socket}`
  return stop
}
