import { expect, test } from '@playwright/test'
import { startInTheme } from './axe.ts'
import { mockApi } from './mock-api.ts'

/**
 * Screenshots for docs/screenshots/phase-04. Not a test: run with SCREENSHOTS=1 npm run test:e2e.
 * The API is mocked, so the shells show navigation and placeholders only (no sample data exists).
 */
const OUT = '../docs/screenshots/phase-04'

test.skip(!process.env.SCREENSHOTS, 'Set SCREENSHOTS=1 to refresh the documentation screenshots.')
test.use({ viewport: { width: 1440, height: 900 } })

for (const theme of ['light', 'dark'] as const) {
  test(`login (${theme})`, async ({ page }) => {
    await startInTheme(page, theme)
    await mockApi(page, { role: 'Attendee' })
    await page.goto('/login')
    await expect(page.getByRole('button', { name: 'Sign in' })).toBeVisible()
    await page.screenshot({ path: `${OUT}/login-${theme}.png` })
  })
}

const SHELLS = [
  { name: 'attendee-shell', role: 'Attendee', path: '/app', nav: 'Attendee navigation' },
  { name: 'organizer-shell', role: 'EventOrganizer', path: '/organizer', nav: 'Organizer navigation' },
  { name: 'admin-shell', role: 'SystemAdministrator', path: '/admin', nav: 'Admin navigation' },
] as const

for (const shell of SHELLS) {
  test(shell.name, async ({ page }) => {
    await startInTheme(page, 'light')
    await mockApi(page, { role: shell.role, signedIn: true })
    await page.goto(shell.path)
    await expect(page.getByRole('navigation', { name: shell.nav })).toBeVisible()
    await page.screenshot({ path: `${OUT}/${shell.name}.png` })
  })
}

test('admin shell (dark)', async ({ page }) => {
  await startInTheme(page, 'dark')
  await mockApi(page, { role: 'SystemAdministrator', signedIn: true })
  await page.goto('/admin/ai-workflows')
  await expect(page.getByRole('navigation', { name: 'Admin navigation' })).toBeVisible()
  await page.screenshot({ path: `${OUT}/admin-shell-dark.png` })
})

test('403 page', async ({ page }) => {
  await startInTheme(page, 'light')
  await mockApi(page, { role: 'Attendee', signedIn: true })
  await page.goto('/admin/users')
  await expect(page.getByRole('heading', { name: "You don't have access to this page" })).toBeVisible()
  await page.screenshot({ path: `${OUT}/forbidden-403.png` })
})
