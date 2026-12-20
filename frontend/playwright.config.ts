import { defineConfig, devices } from '@playwright/test'

/**
 * End-to-end tests in Chromium. The API is never contacted: e2e/mock-api.ts answers every request to
 * http://localhost:5000 with page.route. Two servers:
 * - the production build under `vite preview` (real CSP header, lazy chunks) for almost every test;
 * - the dev server for /dev/ui, which exists only in development builds.
 */
const API_BASE_URL = 'http://localhost:5000'
const PREVIEW_URL = 'http://localhost:4173'
const DEV_URL = 'http://localhost:5174'
const isCI = Boolean(process.env.CI)

export default defineConfig({
  testDir: './e2e',
  fullyParallel: true,
  forbidOnly: isCI,
  retries: isCI ? 1 : 0,
  reporter: isCI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    ...devices['Desktop Chrome'],
    trace: 'retain-on-failure',
  },
  projects: [
    { name: 'preview', use: { baseURL: PREVIEW_URL }, testIgnore: /(dev-ui|real-api[\w-]*)\.spec\.ts/ },
    // Cross-browser smoke only (the full suite stays in Chromium): see e2e/cross-browser-smoke.spec.ts.
    {
      name: 'firefox',
      use: { ...devices['Desktop Firefox'], baseURL: PREVIEW_URL },
      testMatch: /cross-browser-smoke\.spec\.ts/,
    },
    {
      name: 'webkit',
      use: { ...devices['Desktop Safari'], baseURL: PREVIEW_URL },
      testMatch: /cross-browser-smoke\.spec\.ts/,
    },
    { name: 'dev', use: { baseURL: DEV_URL }, testMatch: /dev-ui\.spec\.ts/ },
  ],
  webServer: [
    {
      command: 'npm run build && npm run preview -- --port 4173 --strictPort',
      url: PREVIEW_URL,
      env: { VITE_API_BASE_URL: API_BASE_URL },
      reuseExistingServer: !isCI,
      timeout: 180_000,
    },
    {
      // --bypass-lock: a developer's own dev server (port 5173) may already be running for this project.
      command: 'npm run dev -- --port 5174 --strictPort --bypass-lock',
      url: DEV_URL,
      env: { VITE_API_BASE_URL: API_BASE_URL },
      reuseExistingServer: !isCI,
      timeout: 120_000,
    },
  ],
})
