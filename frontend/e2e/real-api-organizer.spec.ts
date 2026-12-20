import { expect, test, type APIRequestContext } from '@playwright/test'

/**
 * The organizer flow against the real API (see playwright.real-api.config.ts): the organizer creates an event, holds a
 * venue and equipment, budgets and submits it; the approver, venue manager and resource manager act through the API
 * (their portals arrive in Phase 11); the organizer schedules and publishes it and it appears on the public page.
 */
const API = process.env.REAL_API_URL ?? 'http://localhost:5055'
const password = process.env.REAL_API_PASSWORD ?? ''

test.skip(!password, 'Set REAL_API_PASSWORD (the demo users of a throwaway database).')

async function tokenFor(request: APIRequestContext, user: string): Promise<{ Authorization: string }> {
  const response = await request.post(`${API}/api/v1/auth/login`, {
    data: { email: `${user}@eventflow.test`, password },
  })
  expect(response.ok(), `${user} can sign in`).toBe(true)
  const { accessToken } = (await response.json()) as { accessToken: string }
  return { Authorization: `Bearer ${accessToken}` }
}

/** Confirms every held reservation or allocation of the event that the signed-in manager can see. */
async function confirmHolds(request: APIRequestContext, user: string, kind: string, eventId: string) {
  const headers = await tokenFor(request, user)
  const list = await request.get(`${API}/api/v1/${kind}?status=Held&pageSize=100`, { headers })
  expect(list.ok()).toBe(true)
  const { items } = (await list.json()) as { items: { id: string; eventId: string }[] }
  const mine = items.filter((item) => item.eventId === eventId)
  expect(mine.length, `${kind} held for the event`).toBeGreaterThan(0)
  for (const item of mine) {
    const confirmed = await request.post(`${API}/api/v1/${kind}/${item.id}/confirm`, { headers })
    expect(confirmed.ok(), `confirm ${kind}`).toBe(true)
  }
}

test('an organizer takes an event from the wizard to the public page', async ({ page, request }) => {
  test.setTimeout(120_000)
  const problems: string[] = []
  page.on('console', (message) => {
    if (message.type() === 'error' && /Content Security Policy|Refused to/i.test(message.text()))
      problems.push(message.text())
  })
  page.on('pageerror', (error) => problems.push(error.message))
  const stamp = Date.now().toString(36)
  const title = `Real flow ${stamp}`
  const date = new Date(Date.now() + 90 * 86_400_000).toISOString().slice(0, 10)
  const dialog = (name: string) => page.getByRole('alertdialog').getByRole('button', { name })
  const openTab = (name: string) =>
    page.getByRole('navigation', { name: 'Event sections' }).getByRole('link', { name, exact: true }).click()

  await page.goto('/login?returnTo=%2Forganizer%2Fevents%2Fnew')
  await page.getByLabel('E-mail').fill('organizer@eventflow.test')
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()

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
  const eventId = new URL(page.url()).pathname.split('/')[3] ?? ''

  await openTab('Tickets')
  await page.getByLabel('Name').fill('General')
  await page.getByLabel('Price').fill('1500')
  await page.getByRole('button', { name: 'Add ticket type' }).click()
  await expect(page.getByRole('cell', { name: 'General', exact: true })).toBeVisible()

  await openTab('Venue')
  await page
    .getByRole('listitem')
    .filter({ hasText: 'Negombo Beach Terrace' })
    .getByRole('button', { name: 'Hold venue' })
    .click()
  await dialog('Hold venue').click()
  await expect(page.getByText(/is held for this event/)).toBeVisible()

  await openTab('Resources')
  await page.getByLabel('Quantity of Wireless microphone kit').fill('1')
  await page.getByRole('button', { name: 'Hold selected equipment' }).click()
  await expect(page.getByText(/Equipment held/)).toBeVisible()

  await openTab('Budget')
  await page.getByLabel('Total limit').fill('500000')
  await page.getByRole('button', { name: 'Create budget' }).click()
  await expect(page.getByRole('heading', { name: 'Suggested lines' })).toBeVisible()
  for (const box of await page.getByRole('checkbox').all()) await box.check()
  await page.getByRole('button', { name: 'Accept selected' }).click()
  await expect(page.getByText('Suggested lines added.')).toBeVisible()
  await page.getByLabel('Category').selectOption('Catering')
  await page.getByLabel('Description').fill('Lunch for guests')
  await page.getByLabel('Unit cost').fill('90000')
  await page.getByRole('button', { name: 'Add line' }).click()
  await expect(page.getByRole('cell', { name: 'Lunch for guests', exact: true })).toBeVisible()

  await openTab('AI planning')
  await page.getByLabel('Objectives').fill('Check that planning requests are stored by the real API.')
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('Planning request saved (version 1).')).toBeVisible()

  await openTab('Overview')
  await page.getByRole('button', { name: 'Submit for approval' }).click()
  await dialog('Submit for approval').click()
  await expect(page.getByText('Submitted for approval.')).toBeVisible()

  const approver = await tokenFor(request, 'approver')
  const inbox = await request.get(`${API}/api/v1/approvals?status=Pending&pageSize=100`, { headers: approver })
  const { items } = (await inbox.json()) as { items: { id: string; eventId: string }[] }
  const pending = items.find((item) => item.eventId === eventId)
  expect(pending, 'the approver sees the request').toBeTruthy()
  const decided = await request.post(`${API}/api/v1/approvals/${pending?.id ?? ''}/decisions`, {
    headers: approver,
    data: { decision: 'Approve', comment: 'Approved in the real-API check.' },
  })
  expect(decided.ok()).toBe(true)
  await confirmHolds(request, 'venues', 'reservations', eventId)
  await confirmHolds(request, 'resources', 'allocations', eventId)

  await page.reload()
  await page.getByRole('button', { name: 'Schedule' }).click()
  await dialog('Schedule').click()
  await expect(page.getByText('Event scheduled.')).toBeVisible()
  await page.getByRole('button', { name: 'Publish' }).click()
  await dialog('Publish').click()
  await expect(page.getByText('Event published.')).toBeVisible()

  // The CSV's file name crosses origins only because the API exposes Content-Disposition.
  await openTab('Attendees')
  const download = page.waitForEvent('download')
  await page.getByRole('button', { name: 'Export CSV' }).click()
  expect((await download).suggestedFilename()).toMatch(/^attendees-real-flow-.*\.csv$/)

  await page.goto(`/events/real-flow-${stamp}`)
  await expect(page.getByRole('heading', { level: 1, name: title })).toBeVisible()
  await expect(page.getByRole('listitem').filter({ hasText: 'General' })).toBeVisible()
  expect(problems).toEqual([])
})
