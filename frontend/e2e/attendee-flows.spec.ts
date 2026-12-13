import { expect, test, type Page } from '@playwright/test'
import { e2eEvents, mockApi, signIn, watchProblems } from './mock-api.ts'

/** Guest → event → sign in → register → ticket QR → cancel → the notification arrives live. */
async function mainFlow(page: Page) {
  const problems = watchProblems(page)
  const api = await mockApi(page, { role: 'Attendee', events: e2eEvents() })

  await page.goto('/')
  await page.getByRole('link', { name: 'Browse events' }).click()
  await expect(page).toHaveURL('/events')
  await page.getByRole('searchbox', { name: 'Search' }).fill('jazz')
  await page.getByRole('button', { name: 'Search' }).click()
  await expect(page).toHaveURL('/events?q=jazz')
  await page.getByRole('link', { name: 'Harbour Jazz Night' }).click()

  await expect(page.getByRole('heading', { level: 1, name: 'Harbour Jazz Night' })).toBeVisible()
  await expect(page).toHaveTitle('Harbour Jazz Night · EventFlow AI')
  const general = page.getByRole('listitem').filter({ hasText: 'General' })
  await expect(general).toContainText(/LKR\s?1,500\.00/)
  await general.getByRole('link', { name: 'Sign in to register' }).click()
  await expect(page).toHaveURL('/login?returnTo=%2Fevents%2Fharbour-jazz-night')

  await signIn(page, 'Attendee')
  await expect(page).toHaveURL('/events/harbour-jazz-night')
  await page.getByRole('listitem').filter({ hasText: 'General' }).getByRole('button', { name: 'Register' }).click()
  await expect(page.getByText('You are registered (General).')).toBeVisible()

  await page.getByRole('link', { name: 'Go to my tickets' }).click()
  await expect(page).toHaveURL('/app/tickets')
  await page.getByRole('link', { name: 'Show QR code' }).click()
  await expect(page.getByRole('img', { name: /QR code for your General ticket/ })).toBeVisible()
  await expect(page.getByRole('button', { name: 'Add to calendar (.ics)' })).toBeVisible()
  await expect.poll(() => api.liveConnections()).toBe(1)

  await page.goto('/app/registrations')
  await page.getByRole('button', { name: 'Cancel registration' }).click()
  await page.getByRole('alertdialog').getByRole('button', { name: 'Cancel registration' }).click()
  await expect(page.getByText('Registration cancelled.', { exact: true })).toBeVisible()

  // The cancellation's notification is pushed over the hub: the bell updates without a reload.
  await expect(page.getByRole('button', { name: 'Notifications, 1 unread' })).toBeVisible()
  await page.getByRole('button', { name: 'Notifications, 1 unread' }).click()
  await expect(page.getByRole('dialog').getByText('Registration cancelled: Harbour Jazz Night')).toBeVisible()

  expect(problems).toEqual([])
  expect(api.unexpected).toEqual([])
}

test('guest browses, signs in, registers, sees the QR ticket and cancels', async ({ page }) => {
  await mainFlow(page)
})

test.describe('mobile', () => {
  test.use({ viewport: { width: 375, height: 812 }, hasTouch: true, isMobile: true })

  test('the main flow works on a phone', async ({ page }) => {
    await mainFlow(page)
  })
})

test('a sold-out event offers the waitlist', async ({ page }) => {
  const api = await mockApi(page, { role: 'Attendee', signedIn: true, events: e2eEvents() })
  await page.goto('/events/winter-gala')
  const standard = page.getByRole('listitem').filter({ hasText: 'Standard' })
  await expect(standard.getByText('Sold out')).toBeVisible()
  await standard.getByRole('button', { name: 'Join the waitlist' }).click()
  await expect(page.getByText('You are on the waitlist (Standard).')).toBeVisible()

  await page.getByRole('link', { name: 'See my registrations' }).click()
  await page.getByRole('tab', { name: 'Waitlist' }).click()
  await expect(page.getByText('Winter Gala')).toBeVisible()
  expect(api.unexpected).toEqual([])
})

test('the bell updates when the server pushes a notification', async ({ page }) => {
  const api = await mockApi(page, { role: 'Attendee', signedIn: true })
  await page.goto('/app/notifications')
  await expect(page.getByText('No notifications yet')).toBeVisible()
  await expect.poll(() => api.liveConnections()).toBe(1)

  api.notify({
    type: 'registration.promoted',
    title: 'You have a seat: Winter Gala',
    body: 'A seat opened up for Winter Gala. Your ticket is ready.',
    link: '/app/tickets',
  })

  await expect(page.getByRole('button', { name: 'Notifications, 1 unread' })).toBeVisible()
  await expect(page.getByRole('article', { name: 'You have a seat: Winter Gala (unread)' })).toBeVisible()
  await page.getByRole('button', { name: 'Mark all read' }).first().click()
  await expect(page.getByRole('button', { name: 'Notifications', exact: true })).toBeVisible()
  expect(api.unexpected).toEqual([])
})

test('the hub refuses a connection without the signed-in token', async ({ page }) => {
  const api = await mockApi(page, { role: 'Attendee' })
  await page.goto('/events')
  expect(api.liveConnections()).toBe(0)
})
