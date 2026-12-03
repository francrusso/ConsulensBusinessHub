import path from 'node:path'
import tailwindcss from '@tailwindcss/vite'
import react from '@vitejs/plugin-react'
import { defineConfig } from 'vite'

// https://vite.dev/config/
export default defineConfig({
  plugins: [react(), tailwindcss()],
  resolve: {
    alias: { '@': path.resolve(import.meta.dirname, './src') },
  },
  server: {
    port: 5173,
    // In development the API runs on its own port: requests to /api, /health and /hubs are forwarded to it.
    proxy: {
      '/api': 'http://localhost:5216',
      '/health': 'http://localhost:5216',
      '/hubs': { target: 'http://localhost:5216', ws: true },
    },
  },
})
