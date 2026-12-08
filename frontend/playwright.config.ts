import { existsSync } from 'node:fs'
import { defineConfig } from '@playwright/test'

// Some environments ship a Chromium build that differs from the one this Playwright version expects.
const PREINSTALLED_CHROMIUM = '/opt/pw-browsers/chromium-1243/chrome-linux64/chrome'
const executablePath = existsSync(PREINSTALLED_CHROMIUM) ? PREINSTALLED_CHROMIUM : undefined

export default defineConfig({
  testDir: './e2e',
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  use: {
    baseURL: 'http://127.0.0.1:5173',
    launchOptions: { executablePath },
  },
  webServer: [
    {
      // DEVELOPMENT ONLY. --no-launch-profile is required, otherwise launchSettings.json overrides ASPNETCORE_URLS.
      command: 'cd ../backend && ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://127.0.0.1:5080 dotnet run --no-launch-profile --project src/BplDocs.Api',
      url: 'http://127.0.0.1:5080/healthz',
      reuseExistingServer: true,
      timeout: 180_000,
    },
    { command: 'npm run dev -- --host 127.0.0.1', url: 'http://127.0.0.1:5173', reuseExistingServer: true },
  ],
})
