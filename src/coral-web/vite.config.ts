import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// The API is proxied so the web session cookie is same-origin. CORAL_API points at a test server.
const api = process.env.CORAL_API ?? 'http://127.0.0.1:5037'

export default defineConfig({
  plugins: [react()],
  // /hubs: the playback hub (Play on), over WebSockets.
  server: { proxy: { '/api': { target: api, changeOrigin: true }, '/hubs': { target: api, changeOrigin: true, ws: true } } },
  preview: { proxy: { '/api': { target: api, changeOrigin: true }, '/hubs': { target: api, changeOrigin: true, ws: true } } },
})
