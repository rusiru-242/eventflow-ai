import { expect, test, type Page } from '@playwright/test'
import type { RoleName } from '../src/test/role-permissions.ts'
import { seriousViolations, startInTheme } from './axe.ts'
import { EXPECTED_LANDING } from './expected-nav.ts'
import { mockApi, signIn, watchProblems } from './mock-api.ts'

/** Signs in through the form and waits for the role's landing page. */
async function signInAs(page: Page, role: RoleName) {
  const problems = watchProblems(page)
  const api = await mockApi(page, { role })
  await page.goto('/login')
  await signIn(page, role)
  await expect(page).toHaveURL(EXPECTED_LANDING[role].path)
  return { api, problems }
}

/** `YYYY-MM-DDT HH:00` for a datetime-local input, `days` from today. */
function localInput(days: number, hour: number): string {
  const day = new Date(Date.now() + days * 86_400_000).toISOString().slice(0, 10)
  return `${day}T${String(hour).padStart(2, '0')}:00`
}

async function openApproval(page: Page) {
  await page
    .getByRole('list', { name: 'Approval requests' })
    .getByRole('link', { name: /Harbour Product Launch/ })
    .click()
  await expect(page.getByRole('heading', { level: 1, name: 'Harbour Product Launch' })).toBeVisible()
}

test('an approver approves a request and the quorum moves', async ({ page }) => {
  const { api, problems } = await signInAs(page, 'EventApprover')
  await openApproval(page)
  await expect(page.getByText('0 of 2 approvals from Event approver')).toBeVisible()

  await page.getByRole('button', { name: 'Approve', exact: true }).click()
  await page.getByRole('dialog').getByRole('button', { name: 'Approve' }).click()

  await expect(page.getByText('1 of 2 approvals from Event approver')).toBeVisible()
  await expect(page.getByRole('progressbar', { name: 'Approvals received' })).toHaveAttribute('value', '1')
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('a venue manager confirms a hold and adds a block', async ({ page }) => {
  const { api, problems } = await signInAs(page, 'VenueManager')

  await page
    .getByRole('navigation', { name: 'Venue screens' })
    .getByRole('link', { name: /calendar/ })
    .click()
  await page.getByRole('button', { name: 'Confirm Harbour Product Launch' }).click()
  await expect(page.getByText('Reservation confirmed')).toBeVisible()
  await expect(page.getByRole('list', { name: 'Calendar days' }).getByText('Confirmed')).toBeVisible()

  await page.getByRole('navigation', { name: 'Venue screens' }).getByRole('link', { name: 'Venues' }).click()
  await page.getByRole('link', { name: 'Harbour Hall' }).click()
  await page.getByLabel('From').fill(localInput(2, 9))
  await page.getByLabel('To').fill(localInput(2, 12))
  await page.getByLabel('Reason').fill('Floor repairs')
  await page.getByRole('button', { name: 'Add block' }).click()
  await expect(page.getByText('Floor repairs')).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('a resource manager confirms an allocation and records check-out and return', async ({ page }) => {
  const { api, problems } = await signInAs(page, 'ResourceManager')

  await page.getByRole('navigation', { name: 'Resource screens' }).getByRole('link', { name: 'Allocations' }).click()
  await page.getByRole('button', { name: /^Confirm Wireless microphone/ }).click()
  await expect(page.getByText('Allocation confirmed')).toBeVisible()

  await page.getByRole('button', { name: /^Movements of Wireless microphone/ }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('Quantity').fill('4')
  await dialog.getByRole('button', { name: 'Record movement' }).click()
  await expect(dialog.getByRole('list', { name: 'Movement history' })).toContainText('Check out × 4')

  await dialog.getByLabel('Movement', { exact: true }).selectOption('Return')
  await dialog.getByRole('button', { name: 'Record movement' }).click()
  await expect(dialog.getByRole('list', { name: 'Movement history' })).toContainText('Return × 4')
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('an administrator creates a staff user and edits role permissions', async ({ page }) => {
  const { api, problems } = await signInAs(page, 'SystemAdministrator')
  const nav = page.getByRole('navigation', { name: 'Admin navigation' })

  await nav.getByRole('link', { name: 'Users' }).click()
  await page.getByRole('button', { name: 'Create staff user' }).click()
  const dialog = page.getByRole('dialog')
  await dialog.getByLabel('First name').fill('Kamala')
  await dialog.getByLabel('Last name').fill('Silva')
  await dialog.getByLabel('E-mail').fill('kamala@example.test')
  await dialog.getByLabel('Venue manager').check()
  await dialog.getByRole('button', { name: 'Create and send e-mail' }).click()
  await expect(page.getByRole('link', { name: 'Kamala Silva' })).toBeVisible()

  await nav.getByRole('link', { name: 'Roles' }).click()
  await expect(page.getByRole('checkbox', { name: 'System administrator: venues.read' })).toBeDisabled()
  await page.getByRole('checkbox', { name: 'Resource manager: venues.read' }).check()
  await page.getByRole('button', { name: 'Save changes' }).click()
  await page.getByRole('dialog').getByLabel('Reason').fill('They plan equipment by venue')
  await page.getByRole('dialog').getByRole('button', { name: 'Save' }).click()
  await expect(page.getByText('Permissions saved')).toBeVisible()
  await expect(page.getByRole('checkbox', { name: 'Resource manager: venues.read' })).toBeChecked()
  await expect(page.getByText('No unsaved changes')).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

const AXE_PAGES: { name: string; path: string; ready: string }[] = [
  { name: 'overview', path: '/admin', ready: 'System health' },
  { name: 'approval detail', path: '/admin/approvals/apr-1', ready: 'Readiness' },
  { name: 'reservation calendar', path: '/admin/venues/reservations', ready: 'Bookings in this view' },
  { name: 'audit logs', path: '/admin/audit-logs', ready: 'No entries match' },
  { name: 'AI workflows', path: '/admin/ai-workflows', ready: 'Harbour Jazz Night' },
  { name: 'AI run', path: '/admin/ai-workflows/run-1', ready: 'Planning run' },
]

for (const theme of ['light', 'dark'] as const) {
  for (const { name, path, ready } of AXE_PAGES) {
    test(`${name} has no serious accessibility violations (${theme})`, async ({ page }) => {
      await startInTheme(page, theme)
      await mockApi(page, { role: 'SystemAdministrator', signedIn: true })
      await page.goto(path)
      await expect(page.getByText(ready).first()).toBeVisible()
      expect(await seriousViolations(page)).toEqual([])
    })
  }
}

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 844 } })

  test('the approval center can be used without sideways scrolling', async ({ page }) => {
    await signInAs(page, 'EventApprover')
    const overflow = () => page.evaluate(() => document.documentElement.scrollWidth - window.innerWidth)
    await expect(page.getByRole('list', { name: 'Approval requests' })).toBeVisible()
    expect(await overflow()).toBeLessThanOrEqual(0)

    await openApproval(page)
    expect(await overflow()).toBeLessThanOrEqual(0)
    await page.getByRole('button', { name: 'Request changes' }).click()
    await page.getByRole('dialog').getByLabel('Comment').fill('Add a catering line.')
    await page.getByRole('dialog').getByRole('button', { name: 'Request changes' }).click()
    await expect(page.getByText('Decision recorded')).toBeVisible()
  })
})
