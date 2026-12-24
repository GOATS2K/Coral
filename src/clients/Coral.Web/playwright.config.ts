import { existsSync } from 'node:fs'
import { defineConfig, firefox } from '@playwright/test'

// Browser tests for Coral.Web (e2e/). The API is mocked by default (e2e/mock-api.ts), so they need no server and no
// music, as in CI. CORAL_E2E=coral runs them against the real server that `bun dev` proxies to: in a kiruna box that
// is the coral service ($KIRUNA_SERVICE_CORAL_URL), with real albums. The headless shell is the browser; audio
// starts without a click, as it does for a user who already clicked.
const coral = process.env.CORAL_E2E === 'coral'
const port = Number(process.env.PW_PORT ?? (coral ? 5191 : 5190))
const ci = !!process.env.CI
// A kiruna box (KIRUNA=1) can have 3 GB of memory. Playwright's default (half the cores) runs out there, and the
// hot-update specs start their own Vite each. 2 workers was the fastest count that passed every time in a box.
const kiruna = !!process.env.KIRUNA

export default defineConfig({
  testDir: 'e2e',
  globalSetup: './e2e/silent-sound.ts',
  fullyParallel: true,
  workers: kiruna ? 2 : undefined,
  forbidOnly: ci,
  retries: 0,
  reporter: ci ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    baseURL: `http://127.0.0.1:${port}`,
    trace: 'retain-on-failure',
    launchOptions: { args: ['--autoplay-policy=no-user-gesture-required'] },
  },
  projects: [
    { name: 'phone', use: { browserName: 'chromium', viewport: { width: 390, height: 844 }, deviceScaleFactor: 3, isMobile: true, hasTouch: true } },
    { name: 'desktop', use: { browserName: 'chromium', viewport: { width: 1280, height: 800 } } },
    // The tests with the tag @firefox: scrolling, keyboard and focus, dragging, audio and sign-in, where browsers differ.
    // CI always runs them. Elsewhere they run when Firefox is there (bunx playwright install firefox).
    ...(ci || existsSync(firefox.executablePath()) ? [{
      name: 'firefox', grep: /@firefox/,
      use: { browserName: 'firefox' as const, viewport: { width: 1280, height: 800 }, launchOptions: { args: [], firefoxUserPrefs: { 'media.autoplay.default': 0, 'general.smoothScroll': false } } },
    }] : []),
  ],
  webServer: {
    command: `bun run dev --port ${port} --strictPort --host 127.0.0.1`,
    url: `http://127.0.0.1:${port}`,
    reuseExistingServer: false,
    // Mocked: the proxy points at a closed port, so no request can reach a real server. Coral: KIRUNA=1 makes the proxy
    // send the API's own origin, so the page signs in by itself (vite.config.ts).
    env: coral ? { KIRUNA: '1' } : { CORAL_API: 'http://127.0.0.1:9' },
    stdout: 'ignore',
    stderr: 'ignore', // Vite forwards the page's console here; the test output already has what failed
  },
})
