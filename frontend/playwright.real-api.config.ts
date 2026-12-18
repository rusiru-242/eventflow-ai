import { defineConfig, devices } from '@playwright/test'

/**
 * The headless real-API check (docs/UI_DESIGN_SYSTEM.md, Testing): the production build against a running EventFlow API on a
 * throwaway database with the demo seed. Nothing is mocked. Start both yourself, then:
 *
 *   REAL_WEB_URL=http://localhost:4175 REAL_API_EMAIL=approver@eventflow.test REAL_API_PASSWORD=... \
 *     npx playwright test -c playwright.real-api.config.ts
 *
 * Never point it at a shared or production database: it registers and cancels a real registration.
 */
export default defineConfig({
  testDir: './e2e',
  testMatch: /real-api[\w-]*\.spec\.ts/,
  workers: 1,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never' }]] : 'list',
  use: {
    ...devices['Desktop Chrome'],
    baseURL: process.env.REAL_WEB_URL ?? 'http://localhost:4175',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
})
