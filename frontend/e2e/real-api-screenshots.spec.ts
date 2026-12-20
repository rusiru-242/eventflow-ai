import { expect, test, type APIRequestContext, type Page } from '@playwright/test'
import { startInTheme } from './axe.ts'

/**
 * Screenshots for docs/screenshots/phase-10, against the real API on a throwaway demo database. Not a test: run with
 * SCREENSHOTS=1 npx playwright test -c playwright.real-api.config.ts real-api-screenshots (after the other real-API
 * specs, so one event has an approval history).
 */
const API = process.env.REAL_API_URL ?? 'http://localhost:5055'
const password = process.env.REAL_API_PASSWORD ?? ''
const OUT = '../docs/screenshots/phase-10'

test.skip(!process.env.SCREENSHOTS || !password, 'Set SCREENSHOTS=1 and REAL_API_PASSWORD to refresh them.')
test.use({ viewport: { width: 1440, height: 900 } })

async function shot(page: Page, name: string) {
  await page.waitForLoadState('networkidle')
  await page.evaluate(() => {
    window.scrollTo(0, 0)
  })
  await page.screenshot({ path: `${OUT}/${name}.png`, fullPage: true })
}

/** A draft of the demo organizer with a ticket type, a budget and two lines, so the tabs show real content. */
async function draftEvent(request: APIRequestContext) {
  const login = await request.post(`${API}/api/v1/auth/login`, {
    data: { email: 'organizer@eventflow.test', password },
  })
  const { accessToken } = (await login.json()) as { accessToken: string }
  const headers = { Authorization: `Bearer ${accessToken}` }
  const categories = (await (await request.get(`${API}/api/v1/event-categories`)).json()) as { id: string }[]
  const day = new Date(Date.now() + 120 * 86_400_000).toISOString().slice(0, 10)
  const post = async (path: string, data: unknown, extra: Record<string, string> = {}) => {
    const response = await request.post(`${API}/api/v1/${path}`, { headers: { ...headers, ...extra }, data })
    expect(response.ok(), `${path}: ${String(response.status())}`).toBe(true)
    return response
  }
  // Drafts left by an earlier run would show twice in the list.
  const mine = await request.get(`${API}/api/v1/events/mine?status=Draft&pageSize=100`, { headers })
  for (const draft of ((await mine.json()) as { items: { id: string; title: string }[] }).items) {
    if (draft.title === 'Partner Summit (demo)') await request.delete(`${API}/api/v1/events/${draft.id}`, { headers })
  }
  const created = await post('events', {
    title: 'Partner Summit (demo)',
    description: 'A one-day summit for partners.',
    categoryId: categories[0]?.id,
    timeZone: 'Asia/Colombo',
    expectedAttendance: 120,
    visibility: 'Public',
    startsAt: `${day}T04:30:00Z`,
    endsAt: `${day}T11:30:00Z`,
  })
  const { id } = (await created.json()) as { id: string }
  await post(`events/${id}/ticket-types`, { name: 'Partner pass', price: '2500', capacity: 120 })
  await post(`events/${id}/budget`, { totalLimit: '600000' })
  await post(`events/${id}/budget/items`, {
    category: 'Catering',
    description: 'Lunch and refreshments',
    quantity: 120,
    unitCost: '1500',
  })
  await post(`events/${id}/budget/items`, {
    category: 'Other',
    description: 'Contingency',
    quantity: 1,
    unitCost: '30000',
  })
  return { id, from: `${day}T04:30:00Z`, to: `${day}T11:30:00Z` }
}

test('organizer portal screenshots', async ({ page, request }) => {
  test.setTimeout(180_000)
  await startInTheme(page, 'light')
  const event = await draftEvent(request)

  await page.goto('/login?returnTo=%2Forganizer')
  await page.getByLabel('E-mail').fill('organizer@eventflow.test')
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in' }).click()
  await expect(page.getByText('Show as table').first()).toBeVisible({ timeout: 15_000 })
  await shot(page, 'dashboard')

  const sections = page.getByRole('navigation', { name: 'Event sections' })
  const openTab = (name: string) => sections.getByRole('link', { name, exact: true }).click()
  const sidebar = page.getByRole('navigation', { name: 'Organizer navigation' })

  await sidebar.getByRole('link', { name: 'My events' }).click()
  await expect(page.getByRole('link', { name: 'Partner Summit (demo)' })).toBeVisible()
  await shot(page, 'events-list')

  await sidebar.getByRole('link', { name: 'New event' }).click()
  await page.getByLabel('Title').fill('Annual Customer Day')
  await page.getByLabel('Category').selectOption({ index: 1 })
  await page.getByRole('button', { name: 'Next' }).click()
  await page.getByLabel('Starts').fill('2027-09-10T09:00')
  await page.getByLabel('Ends').fill('2027-09-10T17:00')
  await shot(page, 'new-event-wizard')

  await sidebar.getByRole('link', { name: 'My events' }).click()
  await page.getByRole('link', { name: 'Partner Summit (demo)' }).click()
  await expect(page.getByRole('heading', { name: 'Readiness' })).toBeVisible()
  await shot(page, 'event-overview')

  await openTab('Venue')
  await page
    .getByRole('listitem')
    .filter({ hasText: 'Kandy Lakeside Pavilion' })
    .getByRole('button', { name: 'Hold venue' })
    .click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Hold venue' }).click()
  await expect(page.getByText(/Hold expires/)).toBeVisible()
  await page.waitForTimeout(4500) // the toast leaves
  await shot(page, 'venue-tab')

  await openTab('Resources')
  await page.getByLabel('Quantity of Full HD projector').fill('2')
  await page.getByRole('button', { name: 'Hold selected equipment' }).click()
  await expect(page.getByRole('table', { name: 'Equipment for this event' })).toBeVisible()
  await page.getByLabel('Quantity of Wireless microphone kit').fill('2')
  await page.waitForTimeout(4500)
  await shot(page, 'resources-tab')

  await openTab('Budget')
  await expect(page.getByRole('table', { name: 'Budget lines' })).toBeVisible()
  await shot(page, 'budget-tab')

  await openTab('AI planning')
  await page.getByLabel('Objectives').fill('Bring partners together to plan next year.')
  await page.getByRole('button', { name: 'Save planning request' }).click()
  await expect(page.getByText('Version 1', { exact: true })).toBeVisible()
  await page.waitForTimeout(4500)
  await shot(page, 'ai-planning')

  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto(`/organizer/events/${event.id}`)
  await expect(page.getByRole('heading', { name: 'Readiness' })).toBeVisible()
  await shot(page, 'mobile-event-overview')
  await page.setViewportSize({ width: 1440, height: 900 })

  // The event the real-API organizer flow published: it has an approval with a decision.
  await page.goto('/organizer/events?sort=updatedAt%3Adesc')
  await page
    .getByRole('link', { name: /^Real flow / })
    .first()
    .click()
  await openTab('Approvals')
  await expect(page.getByText('Approved in the real-API check.')).toBeVisible()
  await shot(page, 'approvals-tab')
})
