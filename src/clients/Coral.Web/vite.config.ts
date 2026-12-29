import react from '@vitejs/plugin-react'
import { execFileSync } from 'node:child_process'
import { readFileSync } from 'node:fs'
import { hostname } from 'node:os'
import { fileURLToPath } from 'node:url'
import { defineConfig, type Plugin } from 'vite'

// The API is proxied so the web session cookie is same-origin. It defaults to the API's own port (5031,
// launchSettings); CORAL_API points at another server, e.g. a scratch test server. In a kiruna box with the coral
// service (.kiruna/areas.yml), KIRUNA_SERVICE_CORAL_URL is that scratch server with real music.
const api = process.env.CORAL_API ?? process.env.KIRUNA_SERVICE_CORAL_URL ?? 'http://127.0.0.1:5031'
console.info(`API proxy → ${api}`)

// In a kiruna box the renderer opens the dev server by the box's name, which changes every run, so Coral can't trust
// that Origin for signing in without a password (Auth:TrustedOrigins). The proxy sends the API's own origin instead,
// which Coral trusts like its own pages. Outside kiruna the browser's Origin goes through as is.
const kiruna = process.env.KIRUNA === '1'
const origin = kiruna ? { headers: { origin: new URL(api).origin } } : {}
// For a server on this computer the Host header stays the address the browser opened, so it matches the page's Origin.
// Coral then trusts the page for signing in without a password, also from another device on the network.
const changeOrigin = kiruna || !['localhost', '127.0.0.1'].includes(new URL(api).hostname)
const proxy = {
  '/api': { target: api, changeOrigin, ...origin },
  '/hubs': { target: api, changeOrigin, ws: true, ...origin },
}

// Settings › About: the app's version (the repo's VERSION file, shared with the server and Coral.Desktop), its commit
// and the commit's date. CORAL_COMMIT and CORAL_COMMIT_DATE come first (the server image has no .git), else git. A
// build without either shows the version alone.
const here = fileURLToPath(new URL('.', import.meta.url))
const versionFile = fileURLToPath(new URL('../../../VERSION', import.meta.url))

function git(...args: string[]) {
  try {
    return execFileSync('git', args, { cwd: here, encoding: 'utf8', stdio: ['ignore', 'pipe', 'ignore'] }).trim() || undefined
  } catch {
    return undefined
  }
}

function buildInfo() {
  let version: string
  try {
    version = readFileSync(versionFile, 'utf8').trim()
  } catch {
    throw new Error(`Coral's VERSION file is missing: ${versionFile}`)
  }
  const commit = process.env.CORAL_COMMIT || git('rev-parse', 'HEAD')
  const date = process.env.CORAL_COMMIT_DATE || git('log', '-1', '--format=%cI')
  return { version, ...(commit && { commit }), ...(date && { date }) }
}

/**
 * __CORAL_BUILD__ for the app. The dev server also answers GET /__coral/build, reading VERSION and git on every
 * request, so a checkout while it runs shows the new version and commit the next time Settings opens.
 */
function coralBuild(): Plugin {
  return {
    name: 'coral-build',
    config: () => ({ define: { __CORAL_BUILD__: JSON.stringify(buildInfo()) } }),
    configureServer(server) {
      server.middlewares.use('/__coral/build', (_req, res) => {
        res.setHeader('Content-Type', 'application/json')
        res.setHeader('Cache-Control', 'no-store')
        res.end(JSON.stringify(buildInfo()))
      })
    },
  }
}

export default defineConfig({
  plugins: [react(), coralBuild()],
  // The licenses of the packages in the build. The server image has them in /app/licenses (Dockerfile).
  build: { license: { fileName: 'licenses.md' } },
  // Shown in development builds when the API can't be reached.
  define: { __CORAL_API__: JSON.stringify(api) },
  // /hubs: the playback hub (Play on), over WebSockets. In a kiruna box (KIRUNA=1) the renderer reaches the dev
  // server by the box's own host name (or kiruna-render), which Vite blocks unless allowed.
  server: {
    ...(kiruna && { allowedHosts: ['kiruna-render', hostname()] }),
    proxy,
  },
  // kiruna's QA preview (.kiruna/preview-web.sh sets CORAL_PREVIEW=1) is opened by a host name the box can't know.
  // It serves a throwaway copy of the test library, so it answers any host name.
  preview: { proxy, ...(process.env.CORAL_PREVIEW === '1' && { allowedHosts: true }) },
})
