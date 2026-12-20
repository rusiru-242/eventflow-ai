import { expect, test, type Page } from '@playwright/test'

/**
 * Screenshots of the staff screens into docs/screenshots/phase-11/, against the real API with demo data (it needs the finished event with movements that
 * real-api-staff.spec.ts leaves behind, so real-api-run.sh runs the screenshot specs LAST: file-name order would run
 * this file first, because "-" sorts before "."). SCREENSHOTS=1 to run.
 */
const password = process.env.REAL_API_PASSWORD ?? ''
const OUT = '../docs/screenshots/phase-11'

test.skip(!password || !process.env.SCREENSHOTS, 'Set REAL_API_PASSWORD and SCREENSHOTS=1.')
test.use({ viewport: { width: 1360, height: 860 }, colorScheme: 'light' })

async function signIn(page: Page, user: string) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(/\/admin/)
}

async function shot(page: Page, name: string) {
  // Toasts and skeletons must be gone before the picture.
  await expect(page.getByRole('status').filter({ hasText: 'Loading' })).toHaveCount(0)
  await page.waitForLoadState('networkidle').catch(() => undefined)
  await page.screenshot({ path: `${OUT}/${name}.png`, animations: 'disabled' })
}

/** Moves within the app (a reload would end the in-memory session). */
async function go(page: Page, link: string) {
  await page
    .getByRole('navigation', { name: 'Admin navigation' })
    .getByRole('link', { name: link, exact: true })
    .click()
}

const tab = (page: Page, screens: string, name: string) =>
  page.getByRole('navigation', { name: screens }).getByRole('link', { name, exact: true }).click()

test('staff screens', async ({ page }) => {
  test.setTimeout(90_000)
  await signIn(page, 'admin')

  await expect(page.getByRole('table', { name: 'Background jobs' })).toBeVisible()
  await expect(page.locator('.recharts-surface').first()).toBeVisible()
  await shot(page, 'overview')

  await go(page, 'Users')
  await expect(page.getByRole('cell').first()).toBeVisible()
  await shot(page, 'users')

  await go(page, 'Roles')
  await expect(page.getByRole('region', { name: 'Permission matrix' })).toBeVisible()
  await shot(page, 'role-matrix')

  await go(page, 'Venues')
  await expect(page.getByRole('link', { name: /Grand Hall/ })).toBeVisible()
  await shot(page, 'venues')

  await tab(page, 'Venue screens', 'Reservation calendar')
  await expect(page.getByRole('list', { name: 'Calendar days' })).toBeVisible()
  await page.getByLabel('Venue', { exact: true }).selectOption({ label: 'Negombo Beach Terrace (demo) (Negombo)' })
  await page.getByRole('button', { name: 'Month' }).click()
  const days = page.getByRole('list', { name: 'Calendar days' })
  for (let month = 0; month < 12; month += 1) {
    await expect(days).toBeVisible()
    await page.waitForLoadState('networkidle')
    if ((await days.getByText(/^(Held|Confirmed|Blocked)$/).count()) > 0) break
    await page.getByRole('button', { name: 'Next month' }).click()
  }
  await shot(page, 'reservation-calendar')

  await go(page, 'Resources')
  await expect(page.getByRole('cell').first()).toBeVisible()
  await shot(page, 'resources')

  await tab(page, 'Resource screens', 'Allocations')
  await page.getByLabel('Status').selectOption('Released')
  await page
    .getByRole('button', { name: /^Movements of .* for Staff flow/ })
    .first()
    .click()
  await expect(page.getByRole('list', { name: 'Movement history' })).toBeVisible()
  await shot(page, 'movements')
  await page.keyboard.press('Escape')

  await go(page, 'Approvals')
  await page.getByLabel('Requests').selectOption('all')
  await expect(page.getByRole('list', { name: 'Approval requests' })).toBeVisible()
  await shot(page, 'approval-inbox')
  await page.getByRole('list', { name: 'Approval requests' }).getByRole('link').first().click()
  await expect(page.getByRole('heading', { name: 'Readiness' })).toBeVisible()
  await shot(page, 'approval-detail')

  await go(page, 'Approvals')
  await tab(page, 'Approval screens', 'Policies')
  await page
    .getByRole('listitem')
    .filter({ hasText: 'High value manual events' })
    .first()
    .getByRole('button', { name: 'Edit' })
    .click()
  await page.getByRole('dialog').getByText('JSON preview').click()
  await shot(page, 'policy-builder')
  await page.keyboard.press('Escape')

  await go(page, 'Audit logs')
  await expect(page.getByRole('cell').first()).toBeVisible()
  await shot(page, 'audit-logs')

  await go(page, 'Settings')
  await expect(page.getByRole('button', { name: 'Save settings' })).toBeVisible()
  await shot(page, 'settings')
})

test('approval center on a phone', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await signIn(page, 'approver')
  await expect(page.getByRole('list', { name: 'Approval requests' })).toBeVisible()
  await shot(page, 'mobile-approval-center')
})
