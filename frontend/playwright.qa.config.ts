import { defineConfig, devices } from '@playwright/test'
import { tmpdir } from 'node:os'
import { join } from 'node:path'

/**
 * The deployed-host QA suite (docs/QA_STAGING.md). Run it through scripts/qa/qa.sh or qa.ps1, which set the environment:
 *
 *   QA_BASE_URL          the web app / gateway URL (required)
 *   QA_ALLOWED_HOSTS     the hosts this run may test, comma-separated (required; refuses everything else)
 *   QA_ALLOW_WRITES=1    also run the mutating role-by-role flows (default: read-only smoke)
 *   QA_CREDENTIALS_FILE  the file `qa-users create` wrote (default: <temp>/eventflow-qa/credentials.json, outside the repository)
 *   QA_REPORT_DIR        where the markdown report and screenshots go (default: <temp>/eventflow-qa/report)
 *
 * Specs are *.qa.ts so that the normal Playwright runs never pick them up.
 */
export const REPORT_DIR = process.env.QA_REPORT_DIR ?? join(tmpdir(), 'eventflow-qa', 'report')

export default defineConfig({
  testDir: './e2e/qa',
  testMatch: /.*\.qa\.ts$/,
  globalSetup: './e2e/qa/global-setup.ts',
  workers: 1,
  // One retry: the API throttles sign-ins to 10 a minute per address, and the role walk can brush against it (the retry waits it out).
  retries: 1,
  timeout: 120_000,
  expect: { timeout: 15_000 },
  outputDir: join(REPORT_DIR, 'artifacts'),
  reporter: [['list'], ['./e2e/qa/qa-reporter.ts', { dir: REPORT_DIR }]],
  use: {
    ...devices['Desktop Chrome'],
    baseURL: process.env.QA_BASE_URL,
    screenshot: 'only-on-failure',
    trace: 'off', // traces record request bodies, which include QA passwords at sign-in
    video: 'off',
  },
  projects: [
    { name: 'qa-smoke', testMatch: /(smoke|gateway|roles)\.qa\.ts/ },
    { name: 'qa-flows', testMatch: /flows\.qa\.ts/, dependencies: ['qa-smoke'] },
    { name: 'qa-cleanup', testMatch: /cleanup\.qa\.ts/ },
  ],
})
