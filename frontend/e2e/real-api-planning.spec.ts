import { expect, test, type Page } from '@playwright/test'

/**
 * Phase 14, across the real web app, API and AI service (playwright.real-api.config.ts). Nothing is mocked; the
 * model is the AI service's Fake one (no Google call). Needs a throwaway database with the demo seed and the AI
 * service running. REAL_API_PASSWORD is the demo users' password, REAL_API_URL the API (default http://localhost:5090).
 *
 *   organizer saves a planning request -> proposal with plan sections and passing checks -> Accept applies the budget
 *   outline (event stays Draft) ; a second event: Reject with a reason.
 */
const password = process.env.REAL_API_PASSWORD ?? ''
const apiUrl = process.env.REAL_API_URL ?? 'http://localhost:5090'
const stamp = process.env.REAL_AI_STAMP ?? String(Date.now())
const shots = '../docs/screenshots/phase-14'

test.skip(!password, 'Set REAL_API_PASSWORD.')

async function signIn(page: Page, user: string, landing: RegExp) {
  await page.goto('/login')
  await page.getByLabel('E-mail').fill(`${user}@eventflow.test`)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page).toHaveURL(landing)
}

async function createEvent(page: Page, title: string): Promise<string> {
  const date = new Date(Date.now() + (100 + Math.floor(Math.random() * 200)) * 86_400_000).toISOString().slice(0, 10)
  await page.getByRole('navigation', { name: 'Organizer navigation' }).getByRole('link', { name: 'New event' }).click()
  await page.getByLabel('Title').fill(title)
  await page.getByLabel('Category').selectOption({ index: 1 })
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Time zone').selectOption('Asia/Colombo')
  await page.getByLabel('Starts').fill(`${date}T10:00`)
  await page.getByLabel('Ends').fill(`${date}T14:00`)
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Expected attendance').fill('100')
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByRole('button', { name: 'Create event' }).click()
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  const id = /\/events\/([0-9a-f-]{36})/.exec(page.url())?.[1]
  expect(id).toBeTruthy()
  return id ?? ''
}

async function addBudget(page: Page, eventId: string) {
  const login = await page.request.post(`${apiUrl}/api/v1/auth/login`, {
    data: { email: 'organizer@eventflow.test', password },
  })
  const token = ((await login.json()) as { accessToken: string }).accessToken
  const created = await page.request.post(`${apiUrl}/api/v1/events/${eventId}/budget`, {
    headers: { Authorization: `Bearer ${token}` },
    data: { totalLimit: '2000000.00' },
  })
  expect(created.status()).toBe(201)
}

async function planFor(page: Page, objectives: string) {
  await page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name: 'AI planning' }).click()
  await page.getByLabel('Objectives').fill(objectives)
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('A planning run is queued.')).toBeVisible()
  await expect(page.getByRole('link', { name: 'Read the proposal' })).toBeVisible({ timeout: 90_000 })
  await page.getByRole('link', { name: 'Read the proposal' }).click()
}

test('a proposal is validated, accepted and applied; another is rejected with a reason', async ({ page }) => {
  test.setTimeout(240_000)
  await signIn(page, 'organizer', /\/organizer$/)

  // Accept
  const first = await createEvent(page, `Planning accept ${stamp}`)
  await addBudget(page, first)
  await planFor(page, 'Bring our partners together to launch the new product line.')
  for (const name of ['Event outline', 'Tasks', 'Venue criteria', 'Equipment needs', 'Budget outline', 'Assumptions']) {
    await expect(page.getByRole('heading', { name })).toBeVisible()
  }
  await expect(page.getByText('AI-generated suggestion — review before accepting').first()).toBeVisible()
  await expect(page.getByText('The agenda fits inside the event')).toBeVisible()
  await page.screenshot({ path: `${shots}/organizer-proposal-validated.png`, fullPage: true })

  await page.getByRole('button', { name: 'Accept suggestion' }).click()
  await page.screenshot({ path: `${shots}/organizer-accept-confirm.png` })
  await page.getByRole('button', { name: 'Accept', exact: true }).click()
  await expect(page.getByText(/Accepted\. Applied: budget outline/)).toBeVisible()
  await expect(page.getByText('Accepted by the organizer.')).toBeVisible()
  await expect(page.getByRole('button', { name: 'Accept suggestion' })).toHaveCount(0)
  await page.screenshot({ path: `${shots}/organizer-proposal-accepted.png`, fullPage: true })

  // The budget now holds the AI lines; the event is still a draft.
  await page.goto(`/organizer/events/${first}/budget`)
  await expect(page.getByText('Venue').first()).toBeVisible()
  await page.screenshot({ path: `${shots}/organizer-budget-after-accept.png`, fullPage: true })

  // Reject
  await page.goto('/organizer')
  const second = await createEvent(page, `Planning reject ${stamp}`)
  expect(second).not.toBe(first)
  await planFor(page, 'A smaller gathering for the regional team, with a long lunch.')
  await page.getByRole('button', { name: 'Reject', exact: true }).click()
  await expect(page.getByRole('button', { name: 'Reject suggestion' })).toBeDisabled()
  await page.getByLabel('Reason').fill('The agenda is too packed.')
  await page.screenshot({ path: `${shots}/organizer-reject-dialog.png` })
  await page.getByRole('button', { name: 'Reject suggestion' }).click()
  await expect(page.getByText('Proposal rejected.')).toBeVisible()
  await expect(page.getByText('Rejected by the organizer.')).toBeVisible()
  await page.screenshot({ path: `${shots}/organizer-proposal-rejected.png`, fullPage: true })
})
