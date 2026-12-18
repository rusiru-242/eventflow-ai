import { expect, test, type Page } from '@playwright/test'
import { seriousViolations, startInTheme } from './axe.ts'
import { mockApi, signIn, watchProblems } from './mock-api.ts'

/** A wall-clock time `days` from now at 19:00, as a datetime-local value. */
function localDate(days: number, hour: number): string {
  const date = new Date(Date.now() + days * 86_400_000)
  const pad = (n: number) => String(n).padStart(2, '0')
  return `${String(date.getFullYear())}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(hour)}:00`
}

async function signInAsOrganizer(page: Page) {
  const api = await mockApi(page, { role: 'EventOrganizer' })
  await page.goto('/login')
  await signIn(page, 'EventOrganizer')
  await page.waitForURL(/\/(organizer|app|portal)/)
  await page.goto('/organizer')
  return api
}

/** The four wizard steps; ends on the new event's workspace. */
async function createEvent(page: Page, title: string) {
  await page.goto('/organizer/events/new')
  await page.getByLabel('Title').fill(title)
  await page.getByLabel('Category').selectOption({ label: 'Concert' })
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Time zone').selectOption('Asia/Colombo')
  await page.getByLabel('Starts').fill(localDate(30, 19))
  await page.getByLabel('Ends').fill(localDate(30, 23))
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Expected attendance').fill('200')
  await page.getByRole('button', { name: 'Next' }).click()
  await expect(page.getByRole('heading', { name: 'Step 4 of 4: Review' })).toBeVisible()
  await page.getByRole('button', { name: 'Create event' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await expect(page.getByText('Event created as a draft.')).toBeVisible()
}

async function openTab(page: Page, name: string) {
  await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name, exact: true }).click()
}

async function confirm(page: Page, name: string) {
  await page.getByRole('alertdialog').getByRole('button', { name }).click()
}

/** Dashboard → wizard → tickets, venue, equipment, budget → submit → (approved elsewhere) → schedule → publish. */
async function organizerFlow(page: Page) {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await expect(page.getByText('No events yet')).toBeVisible()

  await createEvent(page, 'Harbour Product Launch')
  const submit = page.getByRole('button', { name: 'Submit for approval' })
  await expect(submit).toBeDisabled()
  await expect(page.getByText('2 of 8 done')).toBeVisible()

  await openTab(page, 'Tickets')
  await page.getByLabel('Name').fill('General')
  await page.getByLabel('Price').fill('1500')
  await page.getByRole('button', { name: 'Add ticket type' }).click()
  await expect(page.getByRole('cell', { name: 'General', exact: true })).toBeVisible()

  await openTab(page, 'Venue')
  await page.getByRole('button', { name: 'Hold venue' }).click()
  await confirm(page, 'Hold venue')
  await expect(page.getByText('Harbour Hall is held for this event.')).toBeVisible()
  await expect(page.getByText(/Hold expires/)).toBeVisible()

  await openTab(page, 'Resources')
  await page.getByLabel('Quantity of Wireless microphone').fill('2')
  await expect(page.getByText('10 available')).toBeVisible()
  await page.getByRole('button', { name: 'Hold selected equipment' }).click()
  await expect(page.getByText(/Equipment held/)).toBeVisible()

  await openTab(page, 'Budget')
  await page.getByLabel('Total limit').fill('500000')
  await page.getByRole('button', { name: 'Create budget' }).click()
  await page.getByLabel('Description').fill('Dinner for guests')
  await page.getByLabel('Unit cost').fill('80000')
  await page.getByRole('button', { name: 'Add line' }).click()
  await expect(page.getByRole('cell', { name: 'Dinner for guests', exact: true })).toBeVisible()

  await openTab(page, 'Overview')
  await expect(submit).toBeEnabled()
  await submit.click()
  await confirm(page, 'Submit for approval')
  await expect(page.getByText('Submitted for approval.')).toBeVisible()
  await expect(page.getByRole('heading', { level: 1 }).locator('..').getByText('Under review')).toBeVisible()

  // The approver, venue manager and resource manager act in their own sessions.
  api.organizer.approve()
  await page.reload()
  await page.getByRole('button', { name: 'Schedule' }).click()
  await confirm(page, 'Schedule')
  await expect(page.getByText('Event scheduled.')).toBeVisible()
  await page.getByRole('button', { name: 'Publish' }).click()
  await confirm(page, 'Publish')
  await expect(page.getByText('Event published.')).toBeVisible()

  await page.goto('/events/harbour-product-launch')
  await expect(page.getByRole('heading', { level: 1, name: 'Harbour Product Launch' })).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'General' })).toBeVisible()

  await page.goto('/organizer')
  await expect(page.getByRole('link', { name: 'Harbour Product Launch' })).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
}

test('an organizer plans, submits, schedules and publishes an event', async ({ page }) => {
  await organizerFlow(page)
})

test.describe('on a phone', () => {
  test.use({ viewport: { width: 390, height: 844 }, isMobile: true, hasTouch: true })

  test('the same flow works on a small screen', async ({ page }) => {
    await organizerFlow(page)
  })
})

test('an AI planning request is saved, and there is no proposal without an AI service', async ({ page }) => {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await createEvent(page, 'Partner Summit')

  await openTab(page, 'AI planning')
  await expect(page.getByText('AI planning is a preview')).toBeVisible()
  await page.getByLabel('Objectives').fill('Bring 200 partners together to launch the new product line.')
  await page.getByLabel('Required venue features').fill('projector, wheelchair-access')
  await page.getByRole('button', { name: 'Add item' }).click()
  await page.getByLabel('Item 1', { exact: true }).fill('Wireless microphone')
  await page.getByLabel('Quantity of item 1', { exact: true }).fill('4')
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('Planning request saved (version 1).')).toBeVisible()
  await expect(page.getByText('Version 1', { exact: true })).toBeVisible()

  await page.getByRole('link', { name: 'View AI proposal' }).click()
  await expect(page.getByText('No AI proposal for this event')).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('finding a venue shows the rule-based shortlist, explains the missing AI and holds only after a confirmation', async ({
  page,
}) => {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await createEvent(page, 'Venue Hunt')

  await openTab(page, 'Find venue')
  await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
  await expect(page.getByText('1. Harbour Hall')).toBeVisible()

  await page.getByRole('button', { name: 'Improve with AI' }).click()
  await expect(page.getByText(/AI service is not connected/).first()).toBeVisible()

  await page.getByRole('button', { name: 'Dismiss' }).click()
  await expect(page.getByText('No venue matches').or(page.getByText('Every venue was dismissed'))).toBeVisible()
  await page.getByRole('button', { name: /Show 1 dismissed/ }).click()

  await page.getByRole('button', { name: 'Place hold' }).click()
  await expect(page.getByRole('alertdialog').getByText(/72 hours/)).toBeVisible()
  await confirm(page, 'Place hold')
  await expect(page.getByText('Harbour Hall is held for this event.')).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('finding equipment shows the rule-based list, explains the missing AI and requests a hold only after a confirmation', async ({
  page,
}) => {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await createEvent(page, 'Equipment Hunt')

  await openTab(page, 'Find equipment')
  await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
  await expect(page.getByText('Chairs', { exact: true })).toBeVisible()

  await page.getByRole('button', { name: 'Improve with AI' }).click()
  await expect(page.getByText(/AI service is not connected/).first()).toBeVisible()

  await page.getByRole('button', { name: 'Dismiss' }).click()
  await expect(page.getByText('Every line was dismissed')).toBeVisible()
  await page.getByRole('button', { name: /Show 1 dismissed/ }).click()

  await page.getByRole('button', { name: 'Request allocation' }).click()
  await expect(page.getByRole('alertdialog').getByText(/72 hours/)).toBeVisible()
  await confirm(page, 'Request allocation')
  await expect(page.getByText(/Held: \d+ × Banquet chair/)).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('the budget check shows the failing rule, applies a fix only after a confirmation and then the rule passes', async ({
  page,
}) => {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await createEvent(page, 'Over Budget Gala')

  await openTab(page, 'Budget')
  await page.getByLabel('Total limit').fill('90000')
  await page.getByRole('button', { name: 'Create budget' }).click()
  await page.getByLabel('Description').fill('Dinner for guests')
  await page.getByLabel('Quantity').fill('4')
  await page.getByLabel('Unit cost').fill('30000')
  await page.getByRole('button', { name: 'Add line' }).click()
  await expect(page.getByRole('cell', { name: 'Dinner for guests', exact: true })).toBeVisible()

  await openTab(page, 'Budget check')
  await expect(page.getByText('Rule-based', { exact: true })).toBeVisible()
  await expect(page.getByText('Not met — blocks submission')).toBeVisible()
  await expect(page.getByText('Standard explanation', { exact: true })).toBeVisible()
  await expect(page.getByText(/only compliance verdict/)).toBeVisible()
  await page.getByRole('button', { name: 'Improve with AI' }).click()
  await expect(page.getByText(/AI service is not connected/).first()).toBeVisible()

  await page.getByRole('button', { name: 'Apply fix' }).click()
  await expect(page.getByRole('alertdialog').getByText(/total goes from/)).toBeVisible()
  await confirm(page, 'Apply fix')
  await expect(page.getByText('Fix applied')).toBeVisible()
  await expect(page.getByText('Passes', { exact: true })).toBeVisible()
  await expect(page.getByText('Nothing to fix')).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('the guided AI setup lists the stages and checkpoints and explains the missing AI without blocking the manual path', async ({
  page,
}) => {
  const problems = watchProblems(page)
  const api = await signInAsOrganizer(page)
  await createEvent(page, 'Guided Setup')

  await openTab(page, 'AI setup')
  await expect(page.getByText(/AI service is not connected/)).toBeVisible()
  const stages = page.getByRole('list', { name: 'AI stages' }).getByRole('listitem')
  await expect(stages).toHaveCount(4)
  await expect(stages.first()).toContainText('Not started')
  await expect(page.getByRole('list', { name: 'Checkpoints' }).getByRole('listitem')).toHaveCount(4)
  await expect(page.getByText(/in the last 24 hours: 0 of 12/)).toBeVisible()
  await expect(page.getByRole('button', { name: /Find venue and equipment together/ })).toBeDisabled()
  await page.getByRole('link', { name: 'Open budget check' }).click()
  await expect(page.getByRole('heading', { level: 2, name: 'Budget check' })).toBeVisible()
  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
})

test('a stale save says the event was changed elsewhere', async ({ page }) => {
  await signInAsOrganizer(page)
  await createEvent(page, 'Stale Draft')
  await page.getByLabel('Title').fill('Stale Draft (edited here)')
  // Someone else saved first: the API refuses this page's If-Match.
  await page.route('**/api/v1/events/*', async (route) => {
    if (route.request().method() !== 'PUT') return route.fallback()
    return route.fulfill({
      status: 412,
      headers: {
        'Access-Control-Allow-Origin': 'http://localhost:4173',
        'Access-Control-Allow-Credentials': 'true',
        'Content-Type': 'application/problem+json',
      },
      body: JSON.stringify({ type: 'urn:eventflow:problems:precondition-failed', title: 'Changed.', status: 412 }),
    })
  })
  await page.getByRole('button', { name: 'Save details' }).click()
  await expect(page.getByRole('alert').filter({ hasText: 'This event was changed elsewhere — reload' })).toBeVisible()
})

for (const theme of ['light', 'dark'] as const) {
  test(`organizer pages have no serious axe violations (${theme})`, async ({ page }) => {
    await startInTheme(page, theme)
    await signInAsOrganizer(page)
    await createEvent(page, 'Accessible Event')
    // A toast that is fading out has passing colours but fails a contrast scan; wait for it to leave.
    await expect(page.locator('[data-sonner-toast]')).toHaveCount(0, { timeout: 15_000 })
    const pages: [string, string][] = [
      ['Overview', 'Readiness'],
      ['Tickets', 'Ticket types'],
      ['Venue', 'Available venues'],
      ['Resources', 'Add equipment'],
      ['Budget', 'Create a budget'],
      ['Approvals', 'Approval requests'],
      ['Attendees', 'Attendees'],
      ['Find venue', 'Find a venue'],
      ['Find equipment', 'Find equipment'],
      ['Budget check', 'Budget check'],
      ['AI setup', 'AI-assisted setup'],
      ['AI planning', 'Planning request'],
    ]
    for (const [tab, heading] of pages) {
      await openTab(page, tab)
      await expect(page.getByRole('heading', { level: 2, name: heading })).toBeVisible()
      expect(await seriousViolations(page), `${tab} (${theme})`).toEqual([])
    }
    for (const path of ['/organizer', '/organizer/events', '/organizer/events/new']) {
      await page.goto(path)
      await expect(page.getByRole('heading', { level: 1 })).toBeVisible()
      await page.waitForLoadState('networkidle')
      expect(await seriousViolations(page), `${path} (${theme})`).toEqual([])
    }
  })
}
