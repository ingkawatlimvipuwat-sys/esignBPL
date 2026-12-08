/// <reference types="vitest/config" />
import { defineConfig } from 'vite'
import react from '@vitejs/plugin-react'

export default defineConfig({
  plugins: [react()],
  // Same-origin hosting (D-032): the production build is written where the API serves static files from.
  build: { outDir: '../backend/src/BplDocs.Api/wwwroot', emptyOutDir: true },
  server: { port: 5173, proxy: { '/api': 'http://localhost:5080', '/healthz': 'http://localhost:5080' } },
  // `npm run build && npm run preview` serves the built app with the production Content-Security-Policy (same string as
  // backend Program.cs), to check that nothing in the app needs more than the policy allows (D-032, pdf.js in Stage 3).
  preview: {
    port: 4173, proxy: { '/api': 'http://localhost:5080' },
    headers: { 'Content-Security-Policy': "default-src 'self'; img-src 'self' data:; style-src 'self'; object-src 'self'; worker-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'" },
  },
  test: { environment: 'jsdom', setupFiles: ['./src/test/setup.ts'], include: ['src/**/*.test.{ts,tsx}'] },
})
