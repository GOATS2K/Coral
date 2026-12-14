import react from '@vitejs/plugin-react'
import { hostname } from 'node:os'
import { defineConfig } from 'vite'

// The API is proxied so the web session cookie is same-origin. It defaults to the API's own port (5031,
// launchSettings); CORAL_API points at another server, e.g. a scratch test server.
const api = process.env.CORAL_API ?? 'http://127.0.0.1:5031'
console.info(`API proxy → ${api}`)

export default defineConfig({
  plugins: [react()],
  // Shown in development builds when the API can't be reached (Round W10).
  define: { __CORAL_API__: JSON.stringify(api) },
  // /hubs: the playback hub (Play on), over WebSockets. In a kiruna box (KIRUNA=1) the renderer reaches the dev
  // server by the box's own host name (or kiruna-render), which Vite blocks unless allowed.
  server: {
    ...(process.env.KIRUNA === '1' && { allowedHosts: ['kiruna-render', hostname()] }),
    proxy: { '/api': { target: api, changeOrigin: true }, '/hubs': { target: api, changeOrigin: true, ws: true } },
  },
  preview: { proxy: { '/api': { target: api, changeOrigin: true }, '/hubs': { target: api, changeOrigin: true, ws: true } } },
})
