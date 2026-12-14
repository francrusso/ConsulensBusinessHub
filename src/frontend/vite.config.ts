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
  // Two pages: the Hub (index.html) and the support widget shown in the website iframe (widget.html, D-095).
  build: {
    rollupOptions: { input: { main: path.resolve(import.meta.dirname, 'index.html'), widget: path.resolve(import.meta.dirname, 'widget.html') } },
  },
  server: {
    port: 5173,
    // In development the API runs on its own port: these paths are forwarded to it, so the browser sees a single
    // site (as in production). /signin-google and /auth/complete are the Google sign-in return path.
    proxy: {
      '/api': 'http://localhost:5216',
      '/health': 'http://localhost:5216',
      '/signin-google': 'http://localhost:5216',
      '/auth/complete': 'http://localhost:5216',
      '/hubs': { target: 'http://localhost:5216', ws: true },
    },
  },
})
