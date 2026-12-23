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
// scripts/ci/real-api-run.sh runs Playwright several times (one per phase); each run gets its own REAL_API_OUT folder so a later
// phase does not overwrite the traces and report of an earlier failing one.
const out = process.env.REAL_API_OUT ? `/${process.env.REAL_API_OUT}` : ''

export default defineConfig({
  testDir: './e2e',
  outputDir: `test-results${out}`,
  testMatch: /real-api[\w-]*\.spec\.ts/,
  workers: 1,
  reporter: process.env.CI ? [['list'], ['html', { open: 'never', outputFolder: `playwright-report${out}` }]] : 'list',
  use: {
    ...devices['Desktop Chrome'],
    baseURL: process.env.REAL_WEB_URL ?? 'http://localhost:4175',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
  },
})
