import react from '@vitejs/plugin-react'
import { hostname } from 'node:os'
import { defineConfig } from 'vite'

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
const proxy = {
  '/api': { target: api, changeOrigin: true, ...origin },
  '/hubs': { target: api, changeOrigin: true, ws: true, ...origin },
}

export default defineConfig({
  plugins: [react()],
  // Shown in development builds when the API can't be reached (Round W10).
  define: { __CORAL_API__: JSON.stringify(api) },
  // /hubs: the playback hub (Play on), over WebSockets. In a kiruna box (KIRUNA=1) the renderer reaches the dev
  // server by the box's own host name (or kiruna-render), which Vite blocks unless allowed.
  server: {
    ...(kiruna && { allowedHosts: ['kiruna-render', hostname()] }),
    proxy,
  },
  preview: { proxy },
})
