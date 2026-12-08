import { existsSync } from 'node:fs'
import { defineConfig } from '@playwright/test'

// Checks the BUILT app under the production Content-Security-Policy (vite preview sends the same header as the API).
// Run: npm run build && npx playwright test --config playwright.csp.config.ts   (API must be running on :5080, Development)
const PREINSTALLED_CHROMIUM = '/opt/pw-browsers/chromium-1243/chrome-linux64/chrome'
export default defineConfig({
  testDir: './e2e-csp',
  reporter: [['list']],
  use: { baseURL: 'http://127.0.0.1:4173', launchOptions: { executablePath: existsSync(PREINSTALLED_CHROMIUM) ? PREINSTALLED_CHROMIUM : undefined } },
  webServer: [{ command: 'npm run preview -- --host 127.0.0.1', url: 'http://127.0.0.1:4173', reuseExistingServer: true }],
})
